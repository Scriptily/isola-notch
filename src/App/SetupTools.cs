namespace Isola.App;

/// <summary>The download tools as a step of the setup wizard.</summary>
public static class SetupTools
{
    /// <summary>Every new install gets the tools; over an installed Isola, only one that uses them and is missing them (removed on purpose, or downloads off, they stay gone).</summary>
    internal static bool Wanted(bool installedBefore, bool ready, bool declined, bool downloadsOn) => !ready && (!installedBefore || downloadsOn && !declined);

    internal static async Task<bool> GetAsync(Services.DownloadTools tools, Action<StepState, string> say)
    {
        void Show() { if (tools.Busy) say(StepState.Running, tools.Status); }
        tools.Changed += Show;
        say(StepState.Running, "Starting the download");
        bool ok = await tools.CheckAsync(true).ConfigureAwait(false);
        tools.Changed -= Show;
        // nothing lost without them: Isola tries again as it starts, and every ten minutes after
        say(ok ? StepState.Done : StepState.Skipped, ok ? "Installed: downloads, conversion and recording are ready" : "Couldn't get them now. Isola tries again when it starts");
        return ok;
    }
}
