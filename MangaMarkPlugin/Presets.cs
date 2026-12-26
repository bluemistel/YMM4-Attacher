using System.Collections.Immutable;
using System.IO;
using YukkuriMovieMaker.Commons;
using Newtonsoft.Json;
using YukkuriMovieMaker.Json;

namespace MangaMarkPlugin;

public enum PresetKind
{
    /// <summary>立ち絵ごとの基準点・拡大率・回転角。</summary>
    Tachie,
    /// <summary>感情ごとの漫符の組み合わせ。</summary>
    Mark,
}

public sealed class TachiePreset
{
    public string Name { get; set; } = string.Empty;
    public Animation AnchorX { get; set; } = new(0);
    public Animation AnchorY { get; set; } = new(0);
    public Animation Scale { get; set; } = new(100);
    public Animation Rotation { get; set; } = new(0);
    public bool IsMirrored { get; set; }
}

public sealed class MarkPreset
{
    public string Name { get; set; } = string.Empty;
    public ImmutableList<MarkLayer> Layers { get; set; } = [];
}

public sealed class TachiePresetFile
{
    public List<TachiePreset> Presets { get; set; } = [];
}

public sealed class MarkPresetFile
{
    public List<MarkPreset> Presets { get; set; } = [];
}

/// <summary>
/// プリセットを YMM4 の user フォルダ配下に JSON で保存する。
/// 立ち絵プリセットと漫符プリセットは別のファイルに分ける。読み込んだ内容はメモリにキャッシュする。
/// </summary>
internal static class PresetStore
{
    static readonly Lock sync = new();
    static TachiePresetFile? tachieCache;
    static MarkPresetFile? markCache;
    static readonly Dictionary<(PresetKind, string), string> contentCache = [];

    public static event EventHandler? Changed;

    static string Directory => Path.Combine(AppDirectories.UserDirectory, "plugin_data", "MangaMarkPlugin");
    static string TachiePath => Path.Combine(Directory, "tachie_presets.json");
    static string MarkPath => Path.Combine(Directory, "mark_presets.json");

    public static IReadOnlyList<string> GetNames(PresetKind kind)
    {
        lock (sync)
        {
            return kind == PresetKind.Tachie
                ? [.. Tachie.Presets.Select(x => x.Name)]
                : [.. Marks.Presets.Select(x => x.Name)];
        }
    }

    public static bool Exists(PresetKind kind, string name) => GetNames(kind).Contains(name);

    public static TachiePreset? FindTachie(string name)
    {
        lock (sync)
            return Tachie.Presets.FirstOrDefault(x => x.Name == name);
    }

    public static MarkPreset? FindMarks(string name)
    {
        lock (sync)
            return Marks.Presets.FirstOrDefault(x => x.Name == name);
    }

    /// <summary>保存されている内容を比較用の文字列で返す。プリセットがなければ null。</summary>
    public static string? GetContent(PresetKind kind, string name)
    {
        lock (sync)
        {
            if (contentCache.TryGetValue((kind, name), out var cached))
                return cached;
            object? preset = kind == PresetKind.Tachie ? FindTachie(name) : FindMarks(name);
            if (preset is null)
                return null;
            var content = ToContent(preset);
            contentCache[(kind, name)] = content;
            return content;
        }
    }

    /// <summary>プリセットの中身を比較用の文字列にする。</summary>
    public static string ToContent(object preset) => JsonConvert.SerializeObject(preset);

    public static void Save(TachiePreset preset)
    {
        lock (sync)
        {
            Upsert(Tachie.Presets, preset, x => x.Name);
            contentCache.Remove((PresetKind.Tachie, preset.Name));
            Json.Save(Tachie, TachiePath);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Save(MarkPreset preset)
    {
        lock (sync)
        {
            Upsert(Marks.Presets, preset, x => x.Name);
            contentCache.Remove((PresetKind.Mark, preset.Name));
            Json.Save(Marks, MarkPath);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Rename(PresetKind kind, string oldName, string newName)
    {
        lock (sync)
        {
            if (kind == PresetKind.Tachie)
            {
                var preset = Tachie.Presets.FirstOrDefault(x => x.Name == oldName);
                if (preset is null)
                    return;
                preset.Name = newName;
                Json.Save(Tachie, TachiePath);
            }
            else
            {
                var preset = Marks.Presets.FirstOrDefault(x => x.Name == oldName);
                if (preset is null)
                    return;
                preset.Name = newName;
                Json.Save(Marks, MarkPath);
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
            if (kind == PresetKind.Tachie)
            {
                if (Tachie.Presets.RemoveAll(x => x.Name == name) > 0)
                    Json.Save(Tachie, TachiePath);
            }
            else
            {
                if (Marks.Presets.RemoveAll(x => x.Name == name) > 0)
                    Json.Save(Marks, MarkPath);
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

    static TachiePresetFile Tachie => tachieCache ??= Load<TachiePresetFile>(TachiePath);

    static MarkPresetFile Marks => markCache ??= Load<MarkPresetFile>(MarkPath);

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
