using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Mathematics;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;

namespace AttacherPlugin;

/// <summary>
/// 入力の映像の上（または下）に画像・動画を描いた CommandList を作り、出力に流す。
///
/// 座標は入力の映像のローカル座標（YMM4 ではアイテムの中心が原点）。
/// 画像・動画1つの変換は次の順にかける（Matrix3x2 は行ベクトルなので左から順に適用される）。
///   画像の中心を原点へ → 中心X/Y を原点へ → 左右反転 → 拡大 → 回転 → 配置X/Y へ移動
///   → 基準点の拡大率 → 基準点の回転角 → 基準点へ移動 → 基準点の左右反転（原点を軸に反転）
/// </summary>
internal sealed class AttacherProcessor : IVideoEffectProcessor
{
    const float GuideSize = 24f;

    readonly IGraphicsDevicesAndContext devices;
    readonly AttacherEffect item;
    readonly AffineTransform2D outputEffect;
    readonly Dictionary<AttachLayer, AttachSource> sources = [];
    readonly List<Opacity> opacityPool = [];

    ID2D1Image? input;
    ID2D1CommandList? commandList;
    ID2D1SolidColorBrush? guideBrush;
    bool disposed;

    public ID2D1Image Output { get; }

    public AttacherProcessor(IGraphicsDevicesAndContext devices, AttacherEffect item)
    {
        this.devices = devices;
        this.item = item;
        outputEffect = new AffineTransform2D(devices.DeviceContext);
        Output = outputEffect.Output;
    }

    public void SetInput(ID2D1Image? input)
    {
        this.input = input;
        // Update が呼ばれるまでは入力をそのまま出す
        outputEffect.SetInput(0, input, true);
        ReleaseCommandList();
    }

    public void ClearInput()
    {
        input = null;
        outputEffect.SetInput(0, null, true);
        foreach (var opacity in opacityPool)
            opacity.SetInput(0, null, true);
        ReleaseCommandList();
    }

    public DrawDescription Update(EffectDescription desc)
    {
        var drawDesc = desc.DrawDescription;
        if (input is null)
            return drawDesc;

        int frame = desc.ItemPosition.Frame;
        int length = desc.ItemDuration.Frame;
        int fps = desc.FPS;
        var time = desc.ItemPosition.Time;

        var layers = item.Layers;
        RemoveUnusedSources(layers);

        // ---- 基準点側の変換 ----
        var anchor = new Vector2(
            (float)item.AnchorX.GetValue(frame, length, fps),
            (float)item.AnchorY.GetValue(frame, length, fps));
        float scale = (float)(item.Scale.GetValue(frame, length, fps) / 100.0);
        float rotation = DegToRad(item.Rotation.GetValue(frame, length, fps));
        float masterOpacity = (float)(item.Opacity.GetValue(frame, length, fps) / 100.0);
        var global = Matrix3x2.CreateScale(scale)
                   * Matrix3x2.CreateRotation(rotation)
                   * Matrix3x2.CreateTranslation(anchor)
                   * (item.IsMirrored ? Matrix3x2.CreateScale(-1f, 1f) : Matrix3x2.Identity);

        // 入力の映像が最終的に左右反転されて表示されるか（このエフェクトの反転とアイテムの反転の組み合わせ）
        bool flippedOnScreen = item.IsMirrored ^ drawDesc.Invert;

        var draws = new List<AttachDraw>(layers.Count);
        foreach (var layer in layers)
        {
            if (!layer.IsVisible || string.IsNullOrEmpty(layer.FilePath))
                continue;
            var draw = PrepareLayer(layer, time, frame, length, fps, global, flippedOnScreen, masterOpacity);
            if (draw is not null)
                draws.Add(draw.Value);
        }

        bool showGuide = item.ShowGuide && desc.Usage != TimelineSourceUsage.Exporting;
        if (draws.Count == 0 && !showGuide)
        {
            outputEffect.SetInput(0, input, true);
            ReleaseCommandList();
            return drawDesc;
        }

        BuildCommandList(draws, showGuide, anchor, global);
        return drawDesc;
    }

    AttachDraw? PrepareLayer(AttachLayer layer, TimeSpan itemTime, int frame, int length, int fps, Matrix3x2 global, bool flippedOnScreen, float masterOpacity)
    {
        var localTime = itemTime - TimeSpan.FromSeconds(layer.StartTime);
        if (localTime < TimeSpan.Zero)
            return null;
        if (layer.Duration > 0 && localTime >= TimeSpan.FromSeconds(layer.Duration))
            return null;

        if (!sources.TryGetValue(layer, out var source) || source.FilePath != layer.FilePath)
        {
            source?.Dispose();
            source = new AttachSource(devices, layer.FilePath);
            sources[layer] = source;
        }

        var sourceTime = TimeSpan.FromTicks((long)(localTime.Ticks * (layer.PlaybackRate / 100.0)));
        var image = source.GetImage(devices.DeviceContext, sourceTime, layer.PlayMode, layer.StopFrame, out var bounds);
        if (image is null)
            return null;

        float opacity = (float)(layer.Opacity.GetValue(frame, length, fps) / 100.0) * masterOpacity;
        float zoom = (float)(layer.Zoom.GetValue(frame, length, fps) / 100.0);
        if (opacity <= 0f || zoom == 0f)
            return null;

        var imageCenter = new Vector2((bounds.Left + bounds.Right) / 2f, (bounds.Top + bounds.Bottom) / 2f);
        var pivot = new Vector2(
            (float)layer.CenterX.GetValue(frame, length, fps),
            (float)layer.CenterY.GetValue(frame, length, fps));
        var position = new Vector2(
            (float)layer.X.GetValue(frame, length, fps),
            (float)layer.Y.GetValue(frame, length, fps));
        float rotation = DegToRad(layer.Rotation.GetValue(frame, length, fps));

        // 「向きを保つ」がオンで映像が反転表示されるときは、画像・動画を反転し回転の向きも戻して
        // 画面上では反転していない向きに見えるようにする（位置は映像に合わせて反転される）
        bool compensate = layer.KeepOrientation && flippedOnScreen;
        bool flip = layer.IsMirrored ^ compensate;
        if (compensate)
            rotation = -rotation;

        var matrix = Matrix3x2.CreateTranslation(-imageCenter - pivot)
                   * (flip ? Matrix3x2.CreateScale(-1f, 1f) : Matrix3x2.Identity)
                   * Matrix3x2.CreateScale(zoom)
                   * Matrix3x2.CreateRotation(rotation)
                   * Matrix3x2.CreateTranslation(position)
                   * global;

        return new AttachDraw(image, matrix, Math.Clamp(opacity, 0f, 1f), layer.IsBehind);
    }

    void BuildCommandList(List<AttachDraw> draws, bool showGuide, Vector2 anchor, Matrix3x2 global)
    {
        var dc = devices.DeviceContext;
        EnsureOpacityPool(draws.Count);

        var newList = dc.CreateCommandList();
        dc.Target = newList;
        dc.BeginDraw();
        dc.Clear(null);

        int poolIndex = 0;
        foreach (var draw in draws.Where(x => x.IsBehind))
            DrawAttach(dc, draw, poolIndex++);

        dc.Transform = Matrix3x2.Identity;
        dc.DrawImage(input!, compositeMode: CompositeMode.SourceOver);

        foreach (var draw in draws.Where(x => !x.IsBehind))
            DrawAttach(dc, draw, poolIndex++);

        if (showGuide)
            DrawGuide(dc, global);

        dc.Transform = Matrix3x2.Identity;
        dc.EndDraw();
        dc.Target = null;
        newList.Close();

        outputEffect.SetInput(0, newList, true);
        ReleaseCommandList();
        commandList = newList;
    }

    void DrawAttach(ID2D1DeviceContext6 dc, AttachDraw draw, int poolIndex)
    {
        var opacityEffect = opacityPool[poolIndex];
        opacityEffect.SetInput(0, draw.Image, true);
        opacityEffect.Value = draw.Opacity;
        dc.Transform = draw.Matrix;
        using var image = opacityEffect.Output;
        dc.DrawImage(image, InterpolationMode.HighQualityCubic, CompositeMode.SourceOver);
    }

    void DrawGuide(ID2D1DeviceContext6 dc, Matrix3x2 global)
    {
        guideBrush ??= dc.CreateSolidColorBrush(new Color4(1f, 0.2f, 0.4f, 1f));
        // 基準点の位置と、基準点の拡大率・回転角での X 軸・Y 軸の向きに十字を描く
        var center = Vector2.Transform(Vector2.Zero, global);
        var axisX = Vector2.TransformNormal(Vector2.UnitX, global);
        var axisY = Vector2.TransformNormal(Vector2.UnitY, global);
        axisX = axisX.LengthSquared() > 0 ? Vector2.Normalize(axisX) * GuideSize : new Vector2(GuideSize, 0);
        axisY = axisY.LengthSquared() > 0 ? Vector2.Normalize(axisY) * GuideSize : new Vector2(0, GuideSize);
        dc.Transform = Matrix3x2.Identity;
        dc.DrawLine(center - axisX, center + axisX, guideBrush, 3f);
        dc.DrawLine(center - axisY, center + axisY, guideBrush, 3f);
        dc.DrawEllipse(new Ellipse(center, GuideSize / 3f, GuideSize / 3f), guideBrush, 2f);
    }

    void EnsureOpacityPool(int count)
    {
        while (opacityPool.Count < count)
            opacityPool.Add(new Opacity(devices.DeviceContext));
    }

    void RemoveUnusedSources(IReadOnlyCollection<AttachLayer> layers)
    {
        if (sources.Count == 0)
            return;
        var alive = layers.ToHashSet();
        foreach (var key in sources.Keys.Where(x => !alive.Contains(x)).ToList())
        {
            sources[key].Dispose();
            sources.Remove(key);
        }
    }

    void ReleaseCommandList()
    {
        commandList?.Dispose();
        commandList = null;
    }

    static float DegToRad(double degree) => (float)(degree * Math.PI / 180.0);

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        outputEffect.SetInput(0, null, true);
        ReleaseCommandList();
        foreach (var opacity in opacityPool)
        {
            opacity.SetInput(0, null, true);
            opacity.Dispose();
        }
        opacityPool.Clear();
        foreach (var source in sources.Values)
            source.Dispose();
        sources.Clear();
        guideBrush?.Dispose();
        Output.Dispose();
        outputEffect.Dispose();
    }

    readonly record struct AttachDraw(ID2D1Image Image, Matrix3x2 Matrix, float Opacity, bool IsBehind);
}
