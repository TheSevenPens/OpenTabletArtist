using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Dynamics;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The button gate's setting (#471): stored so the daemon's filter gets it, kept ahead of Pen Dynamics,
/// left on by the unapproved-filter sweep, and followed by the app's own previews.</summary>
[Collection(DisplayEnumeratorCollection.Name)]
public class ButtonGateProfileTests
{
    private const string WinInkAbsolute = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";
    private const string PenPointer = OtdHealth.PenOutput.PenPointerModePath;

    private static Settings NewSettings(string outputMode = WinInkAbsolute)
    {
        var profile = new Profile { Tablet = "T", OutputMode = new PluginSettingStore(outputMode) { Path = outputMode } };
        profile.BindingSettings.PenButtons = new PluginSettingStoreCollection();
        for (int i = 1; i <= 2; i++) profile.BindingSettings.PenButtons.Add(PenButtonBinding.MakeDefault(i));
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        PressureCurveProfile.EnsureEnabled(settings);
        return settings;
    }

    private static string[] Paths(Profile p) => p.Filters.Select(f => f!.Path!).ToArray();

    [Fact]
    public void WhatIsSaved_ReachesTheFilter()
    {
        var profile = NewSettings().Profiles.First();
        ButtonGateProfile.Write(profile, 2);
        var saved = profile.Filters.First(f => f!.Path == ButtonGateProfile.FilterTypeName)!;

        // OTD's own code puts the stored settings on the filter, and matches them by property name.
        var filter = new ButtonGateFilter();
        saved.ApplySettings(filter);

        Assert.Equal(2, filter.PenButton);
        Assert.Equal(ButtonGateProfile.FilterTypeName, typeof(ButtonGateFilter).FullName);
        Assert.Equal(2, ButtonGateProfile.Read(profile));
    }

    [Fact]
    public void TheGateRunsBeforeDynamics_AndStaysThereWhenCalibrationIsAdded()
    {
        var settings = NewSettings();
        var profile = settings.Profiles.First();

        ButtonGateProfile.Write(profile, 1);
        Assert.Equal([ButtonGateProfile.FilterTypeName, PressureCurveProfile.FilterTypeName], Paths(profile));

        CalibrationProfile.Write(settings, "T", System.Numerics.Matrix3x2.Identity, enable: true, "f");
        var paths = Paths(profile).ToList();
        Assert.True(paths.IndexOf(ButtonGateProfile.FilterTypeName) < paths.IndexOf(PressureCurveProfile.FilterTypeName));
    }

    [Fact]
    public void ChangingTheButtonKeepsOneFilter_AndOffRemovesIt()
    {
        var profile = NewSettings().Profiles.First();

        ButtonGateProfile.Write(profile, 1);
        ButtonGateProfile.Write(profile, 2);
        Assert.Single(Paths(profile), ButtonGateProfile.FilterTypeName);

        ButtonGateProfile.Write(profile, 0);
        Assert.DoesNotContain(ButtonGateProfile.FilterTypeName, Paths(profile));
        Assert.Equal(0, ButtonGateProfile.Read(profile));
    }

    [Fact]
    public void TheFilterSweeps_LeaveTheGateOn()
    {
        var settings = NewSettings();
        ButtonGateProfile.Write(settings.Profiles.First(), 1);

        Assert.False(ProfileFilterMaintenance.DisableUnapprovedFilters(settings));
        Assert.False(ProfileFilterMaintenance.CleanLegacyFilters(settings)); // unlisted, it would be deleted as a rename leftover
        Assert.Equal(1, ButtonGateProfile.Read(settings.Profiles.First()));
    }

    [Theory]
    [InlineData(WinInkAbsolute)]
    [InlineData(PenPointer)]
    public async Task ChoosingAButton_SavesItOnce_AndThePageSaysSo(string outputMode)
    {
        var settings = NewSettings(outputMode);
        var submitted = new List<Settings>();
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: s => { submitted.Add(s); return Task.FromResult(SettingsApplyOutcome.Live); });
        Assert.Equal(["Off", "Button 1", "Button 2"], vm.ButtonGateChoices.Select(c => c.Label));
        Assert.True(vm.ButtonGateChoices[0].IsSelected);
        Assert.Null(vm.ButtonGateNote);

        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.ButtonGateChoices[1].Select).ExecuteAsync(null);

        Assert.Single(submitted);
        Assert.Equal(1, ButtonGateProfile.Read(submitted[0].Profiles.First()));
        Assert.Equal(1, Assert.Single(vm.ButtonGateChoices, c => c.IsSelected).Button);
        Assert.Contains("button 1", vm.ButtonGateNote);
        Assert.True(vm.PenButtonRows[0].GatesThePen);
        Assert.False(vm.PenButtonRows[1].GatesThePen);
        Assert.True(vm.Dynamics.ShowLiveProcessed);
    }

    [Fact]
    public void ThePenPagePreview_FollowsTheGate()
    {
        var settings = NewSettings();
        ButtonGateProfile.Write(settings.Profiles.First(), 2);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        double processed = -1;
        vm.PreviewSample += (_, p) => processed = p;
        var press = new PenSample(0, 0, 0, 0, Pressure: 0.5, 0, 0, 0, IsDown: true);

        vm.OnPenSample(press with { PenButtons = 0b01 });
        Assert.Equal(0, processed);

        vm.OnPenSample(press with { PenButtons = 0b10 });
        Assert.Equal(0.5, processed, 3);
    }

    [Theory]
    [InlineData("[true,false]", 1, true)]
    [InlineData("[true,false]", 2, false)]
    [InlineData("[false,true]", 2, true)]
    [InlineData("[false,false]", 0, true)]
    [InlineData("null", 1, false)]
    public void AReportsButtons_DecideWhetherItPasses(string buttons, int gate, bool passes)
    {
        var report = JObject.Parse("""
            {"Tablet":{"Properties":{"Specifications":{"Digitizer":{"MaxX":100,"MaxY":100},"Pen":{"MaxPressure":100}}}},
             "Data":{"Position":{"X":1,"Y":1},"Pressure":50}}
            """);
        report["Data"]!["PenButtons"] = JToken.Parse(buttons);

        Assert.True(DeviceReportSample.TryParse(report, out var sample));
        Assert.Equal(passes, sample.PassesGate(gate));
    }
}
