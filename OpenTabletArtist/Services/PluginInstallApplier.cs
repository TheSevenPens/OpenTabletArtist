using System;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using OtdHealth;
using OtdInterop;

namespace OpenTabletArtist.Services;

/// <summary>Applies a plugin install/update outcome to the daemon (#385).</summary>
public static class PluginInstallApplier
{
    public static async Task ApplyAsync(AppSession session, PluginInstallOutcome outcome)
    {
        switch (outcome)
        {
            case PluginInstallOutcome.Installed:
                await session.Daemon.LoadPluginsAsync();
                break;
            case PluginInstallOutcome.Updated:
                await session.RestartDaemonCommand.ExecuteAsync(null);
                break;
        }
    }

    /// <summary>
    /// After the daemon loads a pen-output plugin it didn't have, send it the settings again when a tablet's
    /// output mode comes from that plugin. True when it sent them.
    /// </summary>
    /// <remarks>
    /// The daemon builds a tablet's output mode only when it receives settings. A tablet whose settings name the
    /// Windows Ink mode while the plugin is missing (it was uninstalled, or the settings came from another PC) is
    /// set up with no output mode at all, and loading the plugin afterwards doesn't revisit it: the pen stayed
    /// dead until something else changed the settings or the daemon restarted. An ordinary apply can't fix that,
    /// because applying unchanged settings sends nothing, so they are resent. An update restarts the daemon,
    /// which rebuilds everything, so it needs none of this.
    /// </remarks>
    public static Task<bool> ResendIfUsedAsync(AppSession session, PenOutputBackend backend) =>
        ResendIfUsedAsync(session.CurrentSettings, backend, session.ResendSettingsAsync);

    /// <summary>The decision and the send, apart from the session so they can be tested.</summary>
    internal static async Task<bool> ResendIfUsedAsync(Settings? current, PenOutputBackend backend,
        Func<Task<SettingsApplyOutcome>> resend)
    {
        if (current is null || !UsesPlugin(current, backend)) return false;
        await resend();
        return true;
    }

    /// <summary>Whether any tablet's output mode comes from <paramref name="backend"/>'s plugin. Pure so it can
    /// be tested.</summary>
    internal static bool UsesPlugin(Settings settings, PenOutputBackend backend) =>
        settings.Profiles.Any(p => PenOutput.BackendOf(p.OutputMode?.Path) == backend);
}
