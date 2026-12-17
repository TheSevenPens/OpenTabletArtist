using System;
using System.Collections.Generic;
using System.Linq;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// One plugin on driver › plugins. Every plugin has a name, a version and a status; the rest is there when it is known,
/// so one card can say more than another. The two pen-output plugins have the most to say, and have a card even when
/// they aren't installed, since that is where they are installed from.
/// </summary>
/// <param name="About">What the plugin does.</param>
/// <param name="Status">The word on the card's chip; empty while nothing is known.</param>
/// <param name="Warn">The status is something to look at.</param>
/// <param name="Note">What is missing, or that it couldn't be checked. Empty when the status says it all.</param>
/// <param name="Facts">What its status rests on.</param>
/// <param name="Driver">The driver it needs, which links to that driver's tab.</param>
/// <param name="UsedBy">The connected tablets that use it.</param>
/// <param name="Actions">What installs, updates and removes it (a <see cref="PenPluginViewModel"/>; typed as object so
/// the page can be tested without a daemon session). Null for a plugin OTA doesn't manage.</param>
public sealed record PluginCard(string Name, string Version, string About, string Status, bool Warn, string Note,
    IReadOnlyList<PenOutputStatusLine> Facts, PenOutputStatusLine? Driver, string UsedBy, object? Actions)
{
    public ChipKind StatusKind => Warn ? ChipKind.Warning : ChipKind.Accent;
    public ChipKind DriverKind => Driver is { IsProblem: true } ? ChipKind.Warning : ChipKind.Accent;

    /// <summary>The driver's chip: what it is, how it is, and that it leads somewhere.</summary>
    public string DriverText => Driver == null ? "" : $"{Driver.Label}: {Driver.Value.ToLowerInvariant()} ›";

    /// <summary>A plugin OTA knows nothing more about.</summary>
    /// <param name="usedBy">The connected tablets with one of its output modes or filters on. None says nothing: a
    /// plugin can also be used by a button or run on its own, which isn't looked into.</param>
    public static PluginCard For(PluginInfo plugin, IReadOnlyCollection<string> usedBy) =>
        new(plugin.Name, plugin.Version,
            plugin.Name == PressurePluginPaths.PluginFolderName
                ? "OpenTabletArtist's own plugin: the pressure curve, smoothing, hover and calibration."
                : plugin.Description,
            "Installed", false, "", [], null, PenOutputStatus.UsedBy(usedBy), null);

    /// <summary>A pen-output plugin, installed or not.</summary>
    /// <param name="found">Its folder; null when there is none.</param>
    /// <param name="searched">Whether the plugin folder could be read at all. When it couldn't, a missing
    /// <paramref name="found"/> means nothing.</param>
    public static PluginCard ForPenOutput(string name, string about, PenOutputStatus status, PluginInfo? found,
        bool searched, object actions)
    {
        bool missing = found == null && searched;
        var (word, warn) = status.Unavailable ? ("Not available", true)
            : missing ? ("Not installed", true)
            : status.Ready == true ? ("Ready", false)
            : status.NotReady ? ("Not ready", true)
            : (found == null ? "" : "Installed", false);
        return new(name, found?.Version ?? "", about, word, warn, status.Ready == true ? "" : status.Summary,
            status.Lines, status.Driver, status.Tablets, actions);
    }

    // The facts by value, so that a health check that found nothing new doesn't count as a change: the page would
    // rebuild the card, and close its menu under the user.
    public bool Equals(PluginCard? o) =>
        o is not null && (Name, Version, About, Status, Warn, Note, UsedBy) == (o.Name, o.Version, o.About, o.Status, o.Warn, o.Note, o.UsedBy)
        && Driver == o.Driver && ReferenceEquals(Actions, o.Actions) && Facts.SequenceEqual(o.Facts);

    public override int GetHashCode() => HashCode.Combine(Name, Version, Status, Note, UsedBy);
}
