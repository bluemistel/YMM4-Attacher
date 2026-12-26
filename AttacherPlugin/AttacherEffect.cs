using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using AttacherPlugin.Editors;
using Newtonsoft.Json;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Effects;

namespace AttacherPlugin;

/// <summary>
/// アイテムの基準点に画像・GIF・動画を付ける映像エフェクト。
/// 付けた画像・動画は元の映像に合成するので、このエフェクトより後の拡大・回転・アイテムの左右反転にそのまま追従する。
/// </summary>
[VideoEffect("アタッチャー", [VideoEffectCategories.Decoration], ["アタッチ", "attach", "attacher", "漫符", "まんぷ", "manpu", "感情", "小物", "画像", "動画", "GIF", "WebP"], IsAviUtlSupported = false)]
public sealed class AttacherEffect : VideoEffectBase
{
    const double PositionLimit = 100000;
    internal const string AnchorGroup = "基準点";
    internal const string AttachGroup = "画像・動画";

    public override string Label => string.IsNullOrWhiteSpace(AttachPresetName) ? "アタッチャー" : $"アタッチャー（{AttachPresetName}）";

    // ---------------- 基準点 ----------------

    [Display(GroupName = AnchorGroup, Name = "基準点プリセット", Description = "基準点・拡大率・回転角を、立ち絵などの付ける相手ごとに保存して呼び出す", Order = 0)]
    [PresetPanel(PresetKind.Anchor)]
    public string AnchorPresetName { get => anchorPresetName; set => Set(ref anchorPresetName, value ?? string.Empty); }
    string anchorPresetName = string.Empty;

    [Display(GroupName = AnchorGroup, Name = "基準点X", Description = "画像・動画を付ける基準点。アイテムの中心からの横の位置", Order = 10)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation AnchorX { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = AnchorGroup, Name = "基準点Y", Description = "画像・動画を付ける基準点。アイテムの中心からの縦の位置", Order = 11)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation AnchorY { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = AnchorGroup, Name = "拡大率", Description = "すべての画像・動画の大きさと基準点からの距離にかかる倍率。付ける相手の解像度に合わせる", Order = 12)]
    [AnimationSlider("F1", "%", 0, 400)]
    public Animation Scale { get; } = new(100, 0, 5000);

    [Display(GroupName = AnchorGroup, Name = "回転角", Description = "基準点を中心に、すべての画像・動画を回転する", Order = 13)]
    [AnimationSlider("F1", "°", -360, 360)]
    public Animation Rotation { get; } = new(0, -36000, 36000);

    [Display(GroupName = AnchorGroup, Name = "左右反転", Description = "このエフェクトより前に映像を左右反転するエフェクトがあるときにオンにする。アイテムの左右反転には自動で追従する", Order = 14)]
    [ToggleSlider]
    public bool IsMirrored { get => isMirrored; set => Set(ref isMirrored, value); }
    bool isMirrored;

    [Display(GroupName = AnchorGroup, Name = "基準点を表示", Description = "プレビューに基準点の十字を表示する。動画の出力には表示されない", Order = 15)]
    [ToggleSlider]
    public bool ShowGuide { get => showGuide; set => Set(ref showGuide, value); }
    bool showGuide;

    // ---------------- 画像・動画 ----------------

    [Display(GroupName = AttachGroup, Name = "アタッチプリセット", Description = "画像・動画の組み合わせを「驚き」「焦り」などの名前で保存して呼び出す", Order = 100)]
    [PresetPanel(PresetKind.Attach)]
    public string AttachPresetName { get => attachPresetName; set => Set(ref attachPresetName, value ?? string.Empty, nameof(AttachPresetName), nameof(Label)); }
    string attachPresetName = string.Empty;

    [Display(GroupName = AttachGroup, Name = "不透明度", Description = "すべての画像・動画の不透明度", Order = 101)]
    [AnimationSlider("F1", "%", 0, 100)]
    public Animation Opacity { get; } = new(100, 0, 100);

    [Display(GroupName = AttachGroup, Name = "", Order = 110)]
    [AttachLayerListEditor]
    [JsonProperty(Order = 10)]
    public ImmutableList<AttachLayer> Layers { get => layers; set => Set(ref layers, value ?? []); }
    ImmutableList<AttachLayer> layers = [];

    /// <summary>基準点プリセットの値をこのエフェクトに反映する。</summary>
    internal void ApplyAnchor(AnchorPreset preset)
    {
        AnchorX.CopyFrom(preset.AnchorX);
        AnchorY.CopyFrom(preset.AnchorY);
        Scale.CopyFrom(preset.Scale);
        Rotation.CopyFrom(preset.Rotation);
        IsMirrored = preset.IsMirrored;
        AnchorPresetName = preset.Name;
    }

    /// <summary>このエフェクトの基準点の設定からプリセットを作る。</summary>
    internal AnchorPreset CreateAnchorPreset(string name) => new()
    {
        Name = name,
        AnchorX = CloneAnimation(AnchorX),
        AnchorY = CloneAnimation(AnchorY),
        Scale = CloneAnimation(Scale),
        Rotation = CloneAnimation(Rotation),
        IsMirrored = IsMirrored,
    };

    /// <summary>アタッチプリセットの内容でこのエフェクトの画像・動画を置き換える。</summary>
    internal void ApplyAttach(AttachPreset preset)
    {
        Layers = [.. preset.Layers.Select(CloneLayer)];
        AttachPresetName = preset.Name;
    }

    /// <summary>このエフェクトの画像・動画からプリセットを作る。</summary>
    internal AttachPreset CreateAttachPreset(string name) => new()
    {
        Name = name,
        Layers = [.. Layers.Select(CloneLayer)],
    };

    internal static AttachLayer CloneLayer(AttachLayer layer)
        => YukkuriMovieMaker.Json.Json.GetClone(layer) ?? new AttachLayer();

    static Animation CloneAnimation(Animation animation)
    {
        var clone = new Animation(animation.DefaultValue, animation.MinValue, animation.MaxValue);
        clone.CopyFrom(animation);
        return clone;
    }

    public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => [];

    public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new AttacherProcessor(devices, this);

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
