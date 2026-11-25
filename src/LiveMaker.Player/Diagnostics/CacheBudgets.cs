using System.Collections.Immutable;

namespace LiveMaker.Player.Diagnostics;

internal sealed record CacheBudgets(long Image, long Texture, long Audio, long Atlas)
{
    internal const long MiB = 1024 * 1024;
    internal const int DefaultTier = 128;
    internal static readonly ImmutableArray<int> Tiers = [32, 64, DefaultTier, 256, 512];
    private static readonly CacheBudgets[] Ladder = [.. Tiers.Select(n => new CacheBudgets(n * MiB, n * MiB, n / 2 * MiB, Math.Clamp(n / 8, 8, 64) * MiB))];
    internal static CacheBudgets? ForTier(int tier)
    {
        int i = Tiers.IndexOf(tier); return i < 0 ? null : Ladder[i];
    }
    internal static CacheBudgets Default { get; } = ForTier(DefaultTier)!;
    internal int? Tier { get { int i = Array.IndexOf(Ladder, this); return i < 0 ? null : Tiers[i]; } }
    internal long this[int row] => row switch { 0 => Image, 1 => Texture, 2 => Audio, 3 => Atlas, _ => throw new ArgumentOutOfRangeException(nameof(row)) };

    internal static string Label(ConsoleLocale ui, int? tier, bool annotations = false) => tier switch
    {
        null => ui[UiText.PsCustom],
        32 when annotations => ui[UiText.CacheLeast], DefaultTier when annotations => ui[UiText.CacheDefaultTier],
        _ => FormattableString.Invariant($"{tier} MiB")
    };
    internal static string IdleLabel(ConsoleLocale ui, int seconds) => seconds == 0 ? ui[UiText.CacheOff] : ui.Format(UiText.CacheSeconds, seconds);
}
