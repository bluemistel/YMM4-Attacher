using System.IO;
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
    (int Frame, TimeSpan Start, TimeSpan Hold)? stopPoint;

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
    public ID2D1Image? GetImage(ID2D1DeviceContext dc, TimeSpan time, AttachPlayMode playMode, int stopFrame, out Rect bounds)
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
        else if (playMode == AttachPlayMode.StopAtFrame)
        {
            var (_, start, hold) = GetStopPoint(video, duration, stopFrame);
            sourceTime = time >= start ? hold : AddBias(time, duration);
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

    /// <summary>停止フレーム（1が最初）の表示が始まる時刻と、止めている間に読み込む時刻を求める。</summary>
    (int Frame, TimeSpan Start, TimeSpan Hold) GetStopPoint(IVideoFileSource video, TimeSpan duration, int stopFrame)
    {
        if (stopPoint is { } cached && cached.Frame == stopFrame)
            return cached;

        var last = duration - TimeSpan.FromTicks(1);
        var (start, hold) = IsVariableFrameRate
            ? GetVariableRateStopPoint(video, last, stopFrame - 1)
            : GetConstantRateStopPoint(video, last, stopFrame - 1);
        var result = (stopFrame, start, hold);
        stopPoint = result;
        return result;
    }

    /// <summary>GIF・WebP はフレームごとに表示時間が違い、YMM4 はフレーム番号を表示時間から求める。</summary>
    bool IsVariableFrameRate => Path.GetExtension(FilePath).ToLowerInvariant() is ".gif" or ".webp";

    static (TimeSpan Start, TimeSpan Hold) GetVariableRateStopPoint(IVideoFileSource video, TimeSpan last, int index)
    {
        index = Math.Clamp(index, 0, Math.Max(0, video.GetFrameIndex(last)));
        var start = FindFrameStart(video, last, index);
        var end = FindFrameStart(video, last, index + 1);
        // 境目では前後のフレームが選ばれることがあるので、フレームの中間の時刻で止める
        return (start, start + (end - start) / 2);
    }

    /// <summary>
    /// 動画の GetFrameIndex は「時刻×フレームレート」の四捨五入なので、番号が n に変わる時刻は n-0.5 フレーム目になる。
    /// 最後に番号が変わる時刻からフレームの長さを求めて、停止する時刻を計算する。
    /// </summary>
    static (TimeSpan Start, TimeSpan Hold) GetConstantRateStopPoint(IVideoFileSource video, TimeSpan last, int index)
    {
        int lastIndex = video.GetFrameIndex(last);
        if (lastIndex <= 0)
            return (TimeSpan.Zero, TimeSpan.Zero);
        var frameLength = FindFrameStart(video, last, lastIndex) / (lastIndex - 0.5);
        // 再生できるフレームより後ろを指定されたら「最後のフレームで止める」と同じ時刻で止める
        if (index > (last - TimeSpan.FromMilliseconds(1)) / frameLength)
            return (last, last);
        var start = frameLength * index;
        // 読み込み側の時刻の誤差で前後のフレームが選ばれないように、フレームの少し内側の時刻で止める
        var hold = start + frameLength / 4;
        return (start, hold < last ? hold : last);
    }

    /// <summary>フレーム番号が index 以上になる最初の時刻を1ミリ秒単位で返す。なければ last。</summary>
    static TimeSpan FindFrameStart(IVideoFileSource video, TimeSpan last, int index)
    {
        if (index <= 0)
            return TimeSpan.Zero;
        long low = 0, high = last.Ticks / TimeSpan.TicksPerMillisecond + 1;
        while (low < high)
        {
            long middle = (low + high) / 2;
            var time = TimeSpan.FromTicks(Math.Min(middle * TimeSpan.TicksPerMillisecond, last.Ticks));
            if (video.GetFrameIndex(time) >= index)
                high = middle;
            else
                low = middle + 1;
        }
        return TimeSpan.FromTicks(Math.Min(low * TimeSpan.TicksPerMillisecond, last.Ticks));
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
