using System.Collections.Immutable;
using System.IO;
using YukkuriMovieMaker.Commons;
using Newtonsoft.Json;
using YukkuriMovieMaker.Json;

namespace AttacherPlugin;

public enum PresetKind
{
    /// <summary>付ける相手ごとの基準点・拡大率・回転角。</summary>
    Anchor,
    /// <summary>画像・動画の組み合わせ。</summary>
    Attach,
}

public sealed class AnchorPreset
{
    public string Name { get; set; } = string.Empty;
    public Animation AnchorX { get; set; } = new(0);
    public Animation AnchorY { get; set; } = new(0);
    public Animation Scale { get; set; } = new(100);
    public Animation Rotation { get; set; } = new(0);
    public bool IsMirrored { get; set; }
}

public sealed class AttachPreset
{
    public string Name { get; set; } = string.Empty;
    public ImmutableList<AttachLayer> Layers { get; set; } = [];
}

public sealed class AnchorPresetFile
{
    public List<AnchorPreset> Presets { get; set; } = [];
}

public sealed class AttachPresetFile
{
    public List<AttachPreset> Presets { get; set; } = [];
}

/// <summary>
/// プリセットを YMM4 の user フォルダ配下に JSON で保存する。
/// 基準点プリセットとアタッチプリセットは別のファイルに分ける。読み込んだ内容はメモリにキャッシュする。
/// </summary>
internal static class PresetStore
{
    static readonly Lock sync = new();
    static AnchorPresetFile? anchorCache;
    static AttachPresetFile? attachCache;
    static readonly Dictionary<(PresetKind, string), string> contentCache = [];

    public static event EventHandler? Changed;

    static string Directory => Path.Combine(AppDirectories.UserDirectory, "plugin_data", "AttacherPlugin");
    static string AnchorPath => Path.Combine(Directory, "anchor_presets.json");
    static string AttachPath => Path.Combine(Directory, "attach_presets.json");

    public static IReadOnlyList<string> GetNames(PresetKind kind)
    {
        lock (sync)
        {
            return kind == PresetKind.Anchor
                ? [.. Anchor.Presets.Select(x => x.Name)]
                : [.. Attaches.Presets.Select(x => x.Name)];
        }
    }

    public static bool Exists(PresetKind kind, string name) => GetNames(kind).Contains(name);

    public static AnchorPreset? FindAnchor(string name)
    {
        lock (sync)
            return Anchor.Presets.FirstOrDefault(x => x.Name == name);
    }

    public static AttachPreset? FindAttach(string name)
    {
        lock (sync)
            return Attaches.Presets.FirstOrDefault(x => x.Name == name);
    }

    /// <summary>保存されている内容を比較用の文字列で返す。プリセットがなければ null。</summary>
    public static string? GetContent(PresetKind kind, string name)
    {
        lock (sync)
        {
            if (contentCache.TryGetValue((kind, name), out var cached))
                return cached;
            object? preset = kind == PresetKind.Anchor ? FindAnchor(name) : FindAttach(name);
            if (preset is null)
                return null;
            var content = ToContent(preset);
            contentCache[(kind, name)] = content;
            return content;
        }
    }

    /// <summary>プリセットの中身を比較用の文字列にする。</summary>
    public static string ToContent(object preset) => JsonConvert.SerializeObject(preset);

    public static void Save(AnchorPreset preset)
    {
        lock (sync)
        {
            Upsert(Anchor.Presets, preset, x => x.Name);
            contentCache.Remove((PresetKind.Anchor, preset.Name));
            Json.Save(Anchor, AnchorPath);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Save(AttachPreset preset)
    {
        lock (sync)
        {
            Upsert(Attaches.Presets, preset, x => x.Name);
            contentCache.Remove((PresetKind.Attach, preset.Name));
            Json.Save(Attaches, AttachPath);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Rename(PresetKind kind, string oldName, string newName)
    {
        lock (sync)
        {
            if (kind == PresetKind.Anchor)
            {
                var preset = Anchor.Presets.FirstOrDefault(x => x.Name == oldName);
                if (preset is null)
                    return;
                preset.Name = newName;
                Json.Save(Anchor, AnchorPath);
            }
            else
            {
                var preset = Attaches.Presets.FirstOrDefault(x => x.Name == oldName);
                if (preset is null)
                    return;
                preset.Name = newName;
                Json.Save(Attaches, AttachPath);
            }
            contentCache.Remove((kind, oldName));
            contentCache.Remove((kind, newName));
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Delete(PresetKind kind, string name)
    {
        lock (sync)
        {
            if (kind == PresetKind.Anchor)
            {
                if (Anchor.Presets.RemoveAll(x => x.Name == name) > 0)
                    Json.Save(Anchor, AnchorPath);
            }
            else
            {
                if (Attaches.Presets.RemoveAll(x => x.Name == name) > 0)
                    Json.Save(Attaches, AttachPath);
            }
            contentCache.Remove((kind, name));
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    static void Upsert<T>(List<T> list, T value, Func<T, string> getName)
    {
        var index = list.FindIndex(x => getName(x) == getName(value));
        if (index >= 0)
            list[index] = value;
        else
            list.Add(value);
    }

    static AnchorPresetFile Anchor => anchorCache ??= Load<AnchorPresetFile>(AnchorPath);

    static AttachPresetFile Attaches => attachCache ??= Load<AttachPresetFile>(AttachPath);

    static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return Json.Load<T>(path) ?? new T();
        }
        catch
        {
            // 読めないファイルは次の保存で上書きされるので、その前に退避しておく
            try { File.Copy(path, path + ".broken", overwrite: true); } catch { }
        }
        return new T();
    }
}
