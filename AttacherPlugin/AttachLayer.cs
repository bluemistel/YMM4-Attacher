using System.ComponentModel.DataAnnotations;
using System.IO;
using Newtonsoft.Json;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.ItemEditor.CustomVisibilityAttributes;
using YukkuriMovieMaker.Settings;

namespace AttacherPlugin;

/// <summary>動画・GIF の再生が終わったあとの扱い。</summary>
public enum AttachPlayMode
{
    [Display(Name = "ループ")]
    Loop,
    [Display(Name = "最後のフレームで止める")]
    Hold,
    [Display(Name = "再生後に消す")]
    HideAfterEnd,
    // プロジェクトとプリセットには番号で保存されるので、追加するときは末尾に足す
    [Display(Name = "特定のフレームで止める")]
    StopAtFrame,
}

/// <summary>
/// 画像・動画1つ分の設定。位置は基準点からのずれ（px、基準点の拡大率がかかる前の値）。
/// 中心は画像の中心からの位置で、基準点からのずれの位置に置かれ、拡大・回転の中心になる。
/// </summary>
public sealed class AttachLayer : Animatable
{
    const double PositionLimit = 100000;

    [Display(GroupName = "ファイル", Name = "ファイル", Description = "PNG・GIF・WebP・MP4 などの画像・動画ファイル", Order = 1)]
    [FileSelector(FileGroupType.Texture, ShowThumbnail = true)]
    public string FilePath { get => filePath; set => Set(ref filePath, value ?? string.Empty, nameof(FilePath), nameof(DisplayName)); }
    string filePath = string.Empty;

    [Display(GroupName = "ファイル", Name = "表示", Order = 2)]
    [ToggleSlider]
    public bool IsVisible { get => isVisible; set => Set(ref isVisible, value); }
    bool isVisible = true;

    [Display(GroupName = "ファイル", Name = "後ろに表示", Description = "オンにすると元の映像の後ろに表示する", Order = 3)]
    [ToggleSlider]
    public bool IsBehind { get => isBehind; set => Set(ref isBehind, value); }
    bool isBehind;

    [Display(GroupName = "配置", Name = "X", Description = "基準点からの横の位置", Order = 10)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation X { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = "配置", Name = "Y", Description = "基準点からの縦の位置", Order = 11)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation Y { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = "配置", Name = "拡大率", Order = 12)]
    [AnimationSlider("F1", "%", 0, 400)]
    public Animation Zoom { get; } = new(100, 0, 5000);

    [Display(GroupName = "配置", Name = "回転角", Order = 13)]
    [AnimationSlider("F1", "°", -360, 360)]
    public Animation Rotation { get; } = new(0, -36000, 36000);

    [Display(GroupName = "配置", Name = "中心X", Description = "画像の中心からの位置。この点を配置位置に合わせ、拡大・回転の中心にする", Order = 14)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation CenterX { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = "配置", Name = "中心Y", Description = "画像の中心からの位置。この点を配置位置に合わせ、拡大・回転の中心にする", Order = 15)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation CenterY { get; } = new(0, -PositionLimit, PositionLimit);

    [Display(GroupName = "配置", Name = "不透明度", Order = 16)]
    [AnimationSlider("F1", "%", 0, 100)]
    public Animation Opacity { get; } = new(100, 0, 100);

    [Display(GroupName = "配置", Name = "左右反転", Order = 17)]
    [ToggleSlider]
    public bool IsMirrored { get => isMirrored; set => Set(ref isMirrored, value); }
    bool isMirrored;

    [Display(GroupName = "配置", Name = "向きを保つ", Description = "アイテムを左右反転したとき、位置だけを反転して画像・動画は反転しない（文字入りの画像向け）", Order = 18)]
    [ToggleSlider]
    public bool KeepOrientation { get => keepOrientation; set => Set(ref keepOrientation, value); }
    bool keepOrientation;

    [Display(GroupName = "再生", Name = "開始時間", Description = "アイテムの先頭から表示を始めるまでの時間", Order = 20)]
    [TextBoxSlider("F2", "秒", 0, 10)]
    [Range(0, 3600)]
    public double StartTime { get => startTime; set => Set(ref startTime, Math.Max(0, value)); }
    double startTime;

    [Display(GroupName = "再生", Name = "表示時間", Description = "0のときはアイテムの最後まで表示する", Order = 21)]
    [TextBoxSlider("F2", "秒", 0, 10)]
    [Range(0, 3600)]
    public double Duration { get => duration; set => Set(ref duration, Math.Max(0, value)); }
    double duration;

    [Display(GroupName = "再生", Name = "再生速度", Order = 22)]
    [TextBoxSlider("F1", "%", 0, 400)]
    [Range(0, 10000)]
    public double PlaybackRate { get => playbackRate; set => Set(ref playbackRate, Math.Max(0, value)); }
    double playbackRate = 100;

    [Display(GroupName = "再生", Name = "再生終了後", Description = "GIF・動画の最後まで再生したあとの表示", Order = 23)]
    [EnumComboBox]
    public AttachPlayMode PlayMode { get => playMode; set => Set(ref playMode, value, nameof(PlayMode), nameof(IsStopAtFrame)); }
    AttachPlayMode playMode = AttachPlayMode.Loop;

    [Display(GroupName = "再生", Name = "停止フレーム", Description = "GIF・動画をこのフレームまで再生したら止める。1が最初のフレーム。フレーム数より大きいときは最後のフレームで止める", Order = 24)]
    [TextBoxSlider("F0", "", 1, 100)]
    [Range(1, 1000000)]
    [ShowPropertyEditorWhen(nameof(IsStopAtFrame), true)]
    public int StopFrame { get => stopFrame; set => Set(ref stopFrame, Math.Max(1, value)); }
    int stopFrame = 1;

    /// <summary>「停止フレーム」の欄を表示するか。</summary>
    [JsonIgnore]
    public bool IsStopAtFrame => PlayMode == AttachPlayMode.StopAtFrame;

    /// <summary>一覧に表示する名前（ファイル名）。</summary>
    [JsonIgnore]
    public string DisplayName
        => !string.IsNullOrEmpty(FilePath) ? Path.GetFileNameWithoutExtension(FilePath) : "（ファイル未設定）";

    protected override IEnumerable<IAnimatable> GetAnimatables() => [X, Y, Zoom, Rotation, CenterX, CenterY, Opacity];
}
