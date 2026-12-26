using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using MangaMarkPlugin.Editors;
using Newtonsoft.Json;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Effects;

namespace MangaMarkPlugin;

/// <summary>
/// 立ち絵の基準点に漫符（画像・GIF・動画）を重ねる映像エフェクト。
/// 漫符は立ち絵の画像に合成するので、このエフェクトより後の拡大・回転・アイテムの左右反転にそのまま追従する。
/// </summary>
[VideoEffect("漫符", [VideoEffectCategories.Decoration], ["漫符", "まんぷ", "manpu", "感情", "驚き", "汗", "GIF", "WebP"], IsAviUtlSupported = false)]
public sealed class MangaMarkEffect : VideoEffectBase
{
    const double PositionLimit = 100000;
    internal const string TachieGroup = "立ち絵";
    internal const string MarkGroup = "漫符";

    public override string Label => string.IsNullOrWhiteSpace(MarkPresetName) ? "漫符" : $"漫符（{MarkPresetName}）";

    // ---------------- 立ち絵 ----------------

    [Display(GroupName = TachieGroup, Name = "立ち絵プリセット", Description = "基準点・拡大率・回転角を立ち絵ごとに保存して呼び出す", Order = 0)]
    [PresetPanel(PresetKind.Tachie)]
    public string TachiePresetName { get => tachiePresetName; set => Set(ref tachiePresetName, value ?? string.Empty); }
    string tachiePresetName = string.Empty;

    [Display(GroupName = TachieGroup, Name = "基準点X", Description = "漫符を配置する基準点。立ち絵の中心からの横の位置", Order = 10)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation AnchorX { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = TachieGroup, Name = "基準点Y", Description = "漫符を配置する基準点。立ち絵の中心からの縦の位置", Order = 11)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation AnchorY { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = TachieGroup, Name = "拡大率", Description = "すべての漫符の大きさと基準点からの距離にかかる倍率。立ち絵の解像度に合わせる", Order = 12)]
    [AnimationSlider("F1", "%", 0, 400)]
    public Animation Scale { get; } = new(100, 0, 5000);

    [Display(GroupName = TachieGroup, Name = "回転角", Description = "すべての漫符を基準点を中心に回転する", Order = 13)]
    [AnimationSlider("F1", "°", -360, 360)]
    public Animation Rotation { get; } = new(0, -36000, 36000);

    [Display(GroupName = TachieGroup, Name = "左右反転", Description = "このエフェクトより前に立ち絵の画像を左右反転するエフェクトがあるときにオンにする。アイテムの左右反転には自動で追従する", Order = 14)]
    [ToggleSlider]
    public bool IsMirrored { get => isMirrored; set => Set(ref isMirrored, value); }
    bool isMirrored;

    [Display(GroupName = TachieGroup, Name = "基準点を表示", Description = "プレビューに基準点の十字を表示する。動画の出力には表示されない", Order = 15)]
    [ToggleSlider]
    public bool ShowGuide { get => showGuide; set => Set(ref showGuide, value); }
    bool showGuide;

    // ---------------- 漫符 ----------------

    [Display(GroupName = MarkGroup, Name = "漫符プリセット", Description = "漫符の組み合わせを「驚き」「焦り」などの名前で保存して呼び出す", Order = 100)]
    [PresetPanel(PresetKind.Mark)]
    public string MarkPresetName { get => markPresetName; set => Set(ref markPresetName, value ?? string.Empty, nameof(MarkPresetName), nameof(Label)); }
    string markPresetName = string.Empty;

    [Display(GroupName = MarkGroup, Name = "不透明度", Description = "すべての漫符の不透明度", Order = 101)]
    [AnimationSlider("F1", "%", 0, 100)]
    public Animation Opacity { get; } = new(100, 0, 100);

    [Display(GroupName = MarkGroup, Name = "", Order = 110)]
    [MarkLayerListEditor]
    [JsonProperty(Order = 10)]
    public ImmutableList<MarkLayer> Layers { get => layers; set => Set(ref layers, value ?? []); }
    ImmutableList<MarkLayer> layers = [];

    /// <summary>立ち絵プリセットの値をこのエフェクトに反映する。</summary>
    internal void ApplyTachie(TachiePreset preset)
    {
        AnchorX.CopyFrom(preset.AnchorX);
        AnchorY.CopyFrom(preset.AnchorY);
        Scale.CopyFrom(preset.Scale);
        Rotation.CopyFrom(preset.Rotation);
        IsMirrored = preset.IsMirrored;
        TachiePresetName = preset.Name;
    }

    /// <summary>このエフェクトの立ち絵の設定からプリセットを作る。</summary>
    internal TachiePreset CreateTachiePreset(string name) => new()
    {
        Name = name,
        AnchorX = CloneAnimation(AnchorX),
        AnchorY = CloneAnimation(AnchorY),
        Scale = CloneAnimation(Scale),
        Rotation = CloneAnimation(Rotation),
        IsMirrored = IsMirrored,
    };

    /// <summary>漫符プリセットの漫符でこのエフェクトの漫符を置き換える。</summary>
    internal void ApplyMarks(MarkPreset preset)
    {
        Layers = [.. preset.Layers.Select(CloneLayer)];
        MarkPresetName = preset.Name;
    }

    /// <summary>このエフェクトの漫符からプリセットを作る。</summary>
    internal MarkPreset CreateMarkPreset(string name) => new()
    {
        Name = name,
        Layers = [.. Layers.Select(CloneLayer)],
    };

    internal static MarkLayer CloneLayer(MarkLayer layer)
        => YukkuriMovieMaker.Json.Json.GetClone(layer) ?? new MarkLayer();

    static Animation CloneAnimation(Animation animation)
    {
        var clone = new Animation(animation.DefaultValue, animation.MinValue, animation.MaxValue);
        clone.CopyFrom(animation);
        return clone;
    }

    public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => [];

    public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new MangaMarkProcessor(devices, this);

    public override IEnumerable<string> GetFiles() => Layers.Select(x => x.FilePath).Where(x => !string.IsNullOrEmpty(x));

    public override void ReplaceFile(string from, string to)
    {
        foreach (var layer in Layers)
        {
            if (string.Equals(layer.FilePath, from, StringComparison.OrdinalIgnoreCase))
                layer.FilePath = to;
        }
    }

    protected override IEnumerable<IAnimatable> GetAnimatables()
    {
        yield return AnchorX;
        yield return AnchorY;
        yield return Scale;
        yield return Rotation;
        yield return Opacity;
        foreach (var layer in Layers)
            yield return layer;
    }
}
