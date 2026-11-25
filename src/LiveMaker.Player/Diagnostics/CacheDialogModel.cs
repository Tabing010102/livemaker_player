using System.Collections.Immutable;
using System.Globalization;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Opening settings and four immutable usage rows, sampled on the game thread only.</summary>
internal sealed record CacheDialogSnapshot(CacheBudgets Budgets, int IdleSeconds, ImmutableArray<CacheStatistics> Usage = default);

/// <summary>An uncommitted draft. Refreshing usage or changing the tool language never touches it.</summary>
internal sealed class CacheDialogModel
{
    internal const int Idle = 4;
    private static readonly string[] fields = ["image", "texture", "audio", "atlas"];
    internal static readonly UiText[] Names = [UiText.PsImage, UiText.PsTexture, UiText.PsAudio, UiText.PsAtlas];
    private readonly CacheDialogSnapshot opening;
    internal string[] Values { get; } = new string[5];
    internal bool Never { get; set; }
    internal CacheDialogModel(CacheDialogSnapshot snapshot)
    {
        opening = snapshot; Fill(snapshot.Budgets); Never = snapshot.IdleSeconds == 0;
        Values[Idle] = Number(Never ? CacheLifetime.DefaultIdleSeconds : snapshot.IdleSeconds);
    }
    private static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);
    private int Value(int i) => int.TryParse(Values[i], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1;
    private void Fill(CacheBudgets budgets) { for (int i = 0; i < Idle; i++) Values[i] = Number(budgets[i] / CacheBudgets.MiB); }
    internal void Select(int? tier) { if (tier is int n && CacheBudgets.ForTier(n) is { } b) Fill(b); }
    internal int? Tier
    {
        get
        {
            int tier = Value(0);
            if (CacheBudgets.ForTier(tier) is not { } b) return null;
            for (int i = 1; i < Idle; i++) if (b[i] != Value(i) * CacheBudgets.MiB) return null;
            return tier;
        }
    }
    internal void Restore() { Fill(CacheBudgets.Default); Values[Idle] = Number(CacheLifetime.DefaultIdleSeconds); Never = false; }

    internal bool Prepare(out string[] commands, out int error)
    {
        commands = [];
        for (error = 0; error < Idle; error++) if (Value(error) is < 0 or > 4096) return false;
        if (!Never && Value(Idle) is < 5 or > 3600) return false;
        error = -1;
        List<string> edits = [];
        if (Tier is int tier) edits.Add("cache " + Number(tier));
        else for (int i = 0; i < Idle; i++)
            if (Value(i) * CacheBudgets.MiB != opening.Budgets[i]) edits.Add("cache " + fields[i] + " " + Number(Value(i)));
        int seconds = Never ? 0 : Value(Idle);
        if (seconds != opening.IdleSeconds) edits.Add("cache idle " + (Never ? "off" : Number(seconds)));
        commands = [.. edits]; return true;
    }
}
