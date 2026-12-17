using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletDriver.Desktop;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OtdInterop;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

// The page shows what the view model knows: the "Last loaded" chip on one row, and the sort choice.
public class PresetsViewTests
{
    private sealed class NoHotkeys : IProfileHotkeys
    {
        public HotkeyChord? GetChord(string snapshot) => null;
        public HotkeySetResult SetHotkey(string snapshot, HotkeyChord chord) => HotkeySetResult.Ok;
        public void ClearHotkey(string snapshot) { }
        public void Sync(System.Collections.Generic.IEnumerable<string> snapshotNames) { }
        public void RenameSnapshot(string oldName, string newName) { }
    }

    [AvaloniaFact]
    public async Task TheLoadedPreset_CarriesTheChip_AndTheSortBoxIsBound()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"otapresetview_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        AppSettings.Remove(PresetsViewModel.SortByNameKey);
        try
        {
            var store = new PresetStore(NullOtdLog.Instance);
            store.Save(new Settings(), Path.Combine(dir, "Inking.json"));
            store.Save(new Settings(), Path.Combine(dir, "Sketching.json"));
            var coordinator = new FakeSettingsCoordinator { CurrentSettings = new Settings() };
            var vm = new PresetsViewModel(store, coordinator, new FakeDeviceData(), new FakeDialogService(), new NoHotkeys(),
                new ProfileSwitchService(coordinator, store, () => dir)
                { DefaultSettings = () => Task.FromResult<Settings?>(new Settings()) })
            { PresetDirectory = dir };
            await vm.LoadAsync();
            var view = new PresetsView { DataContext = vm };
            var window = HarnessTests.Show(view);

            // The default settings are the last row, with nothing between, and their Load is under the others.
            var loads = view.GetVisualDescendants().OfType<Button>().Where(b => Equals(b.Content, "Load"))
                .Select(b => (Name: Avalonia.Automation.AutomationProperties.GetName(b),
                    At: b.TranslatePoint(default, view)!.Value))
                .OrderBy(b => b.At.Y).ToList();
            Assert.Equal(3, loads.Count);
            Assert.All(loads, b => Assert.Equal(loads[0].At.X, b.At.X, 0.5));
            Assert.Equal(loads[1].At.Y - loads[0].At.Y, loads[2].At.Y - loads[1].At.Y, 2.0);
            Assert.Equal("Load the default settings", loads[2].Name);

            await vm.LoadPresetCommand.ExecuteAsync("Inking");
            Dispatcher.UIThread.RunJobs();

            var chips = view.GetVisualDescendants().OfType<Border>()
                .Where(b => b.Classes.Contains("LoadedChip") && b.IsEffectivelyVisible).ToList();
            var chip = Assert.Single(chips);
            Assert.Equal("Inking", Assert.IsType<PresetInfo>(chip.DataContext).Name);

            // The built-in default settings take the chip from the preset, and give it back.
            view.GetVisualDescendants().OfType<Button>()
                .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Load the default settings")
                .Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            chip = Assert.Single(view.GetVisualDescendants().OfType<Border>(),
                b => b.Classes.Contains("LoadedChip") && b.IsEffectivelyVisible);
            Assert.Same(vm, chip.DataContext);
            await vm.LoadPresetCommand.ExecuteAsync("Inking");
            Assert.False(vm.DefaultsLastLoaded);

            var sort = view.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Sort by name"));
            sort.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.SortByName);
            window.Close();
        }
        finally
        {
            AppSettings.Remove(PresetsViewModel.SortByNameKey);
            Directory.Delete(dir, true);
        }
    }
}
