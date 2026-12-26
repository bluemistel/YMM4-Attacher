using Vortice.Direct2D1;
using Vortice.Mathematics;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.FileSource;
using YukkuriMovieMaker.Settings;

namespace AttacherPlugin;

/// <summary>
/// 画像・動画1つ分のファイルを読み込む。動画として扱える拡張子（GIF・WebP・MP4 など）は YMM4 の動画読み込みを使い、
/// 読めなければ静止画として読む。
/// </summary>
internal sealed class AttachSource : IDisposable
{
    /// <summary>フレームの境目でひとつ前のフレームが選ばれないよう、YMM4 本体と同じだけ時刻を後ろにずらす。</summary>
    static readonly TimeSpan FrameBoundaryBias = TimeSpan.FromTicks(100);

    readonly IVideoFileSource? video;
    readonly IImageFileSource? image;

    public string FilePath { get; }

    public AttachSource(IGraphicsDevices devices, string filePath)
    {
        FilePath = filePath;
        try
        {
            var fileType = SettingsBase<FileSettings>.Default.FileExtensions.GetFileType(filePath);
            if (fileType.HasFlag(FileType.動画))
                video = VideoFileSourceFactory.Create(devices, filePath);
            if (video is null)
                image = ImageFileSourceFactory.Create(devices, filePath);
        }
        catch
        {
            // 読み込めないファイルは表示しない
            video?.Dispose();
            video = null;
            image = null;
        }
    }

    /// <summary>指定した再生時刻の画像を返す。表示しない時刻なら null。</summary>
    public ID2D1Image? GetImage(ID2D1DeviceContext dc, TimeSpan time, AttachPlayMode playMode, out Rect bounds)
    {
        bounds = default;
        if (image is not null)
        {
            var size = image.Output.Size;
            bounds = new Rect(0, 0, size.Width, size.Height);
            return image.Output;
        }
        if (video is null)
            return null;

        var duration = video.Duration;
        TimeSpan sourceTime;
        if (duration <= TimeSpan.Zero)
        {
            sourceTime = TimeSpan.Zero;
        }
        else if (time < duration)
        {
            sourceTime = AddBias(time, duration);
        }
        else
        {
            switch (playMode)
            {
                case AttachPlayMode.HideAfterEnd:
                    return null;
                case AttachPlayMode.Hold:
                    sourceTime = duration - TimeSpan.FromTicks(1);
                    break;
                default:
                    sourceTime = AddBias(TimeSpan.FromTicks(time.Ticks % duration.Ticks), duration);
                    break;
            }
        }

        video.Update(sourceTime);
        var output = video.Output;
        var local = dc.GetImageLocalBounds(output);
        bounds = new Rect(local.Left, local.Top, local.Right - local.Left, local.Bottom - local.Top);
        return bounds.Width > 0 && bounds.Height > 0 ? output : null;
    }

    static TimeSpan AddBias(TimeSpan time, TimeSpan duration)
    {
        var biased = time + FrameBoundaryBias;
        return biased >= duration ? time : biased;
    }

    public void Dispose()
    {
        video?.Dispose();
        image?.Dispose();
    }
}
