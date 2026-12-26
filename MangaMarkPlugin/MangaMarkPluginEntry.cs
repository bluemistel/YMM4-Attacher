using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Update;

namespace MangaMarkPlugin;

/// <summary>
/// プラグインの一覧とプラグインポータルに出す情報。
/// 映像エフェクトは <see cref="MangaMarkEffect"/> の [VideoEffect] 属性で登録されるので、ここでは登録しない。
/// </summary>
public sealed class MangaMarkPluginEntry : IPlugin
{
    public string Name => "漫符";

    /// <summary>素材の一覧に表示される作者名。</summary>
    public PluginDetailsAttribute? Details { get; } = new() { AuthorName = "あおもや" };

    // プラグインポータルのアップデート確認。GitHub の Releases のタグ（v0.1.0 など）と、csproj の Version を比べる。
    // 生成しただけでは通信しない。Updater は YMM4 の Beta 版の API なので、CS0618 の警告を止める
#pragma warning disable CS0618
    public IPluginUpdater? Updater { get; } = new GitHubReleasesPluginUpdater<MangaMarkPluginEntry>("bluemistel", "YMM4-MangaMark");
#pragma warning restore CS0618
}
