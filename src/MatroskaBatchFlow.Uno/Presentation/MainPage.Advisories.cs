using System.ComponentModel;
using MatroskaBatchFlow.Uno.Models;
using MatroskaBatchFlow.Uno.Utilities;
using static MatroskaBatchFlow.Uno.Presentation.UiText;

namespace MatroskaBatchFlow.Uno.Presentation;

public sealed partial class MainPage
{
    private readonly HashSet<string> _shownAdvisories = new(StringComparer.Ordinal);
    private (ContentDialog Dialog, ItemsControl List)? _startupAdvisories;

    private async void OnAdvisoryStateChanged(object? sender, PropertyChangedEventArgs args)
    {
        // A refresh can correct or withdraw cached warnings while the startup dialog is open.
        if (args.PropertyName == nameof(MainViewModel.AdvisoryWarnings) && _startupAdvisories is { } open)
        {
            if (ViewModel.HasAdvisoryWarnings)
            {
                open.List.ItemsSource = ViewModel.AdvisoryWarnings;
                _shownAdvisories.UnionWith(ViewModel.AdvisoryWarnings.Select(w => w.Advisory.Id));
            }
            else
            {
                open.Dialog.Hide();
            }
            return;
        }

        if (args.PropertyName is nameof(MainViewModel.AdvisoryWarnings) or nameof(MainViewModel.IsBatchOperationRunning))
        {
            await ShowNewAdvisoriesAsync();
        }
    }

    private async Task ShowNewAdvisoriesAsync()
    {
        if (!ViewModel.HasAdvisoryWarnings || ViewModel.IsBatchOperationRunning)
            return;

        await _dialogSemaphore.WaitAsync();
        try
        {
            // An import, an edit or a settings change may have happened while another dialog was open.
            if (XamlRoot is null || ViewModel.IsBatchOperationRunning)
                return;

            var warnings = ViewModel.AdvisoryWarnings.Where(w => !_shownAdvisories.Contains(w.Advisory.Id)).ToArray();
            if (warnings.Length == 0)
                return;

            _shownAdvisories.UnionWith(warnings.Select(w => w.Advisory.Id));
            var list = new ItemsControl
            {
                ItemsSource = warnings,
                ItemTemplate = (DataTemplate)Resources["AdvisoryTemplate"]
            };
            var dialog = new ContentDialog
            {
                Title = Get("AdvisoryDialogTitle"),
                Content = new ScrollViewer { MaxHeight = 360, Content = list },
                CloseButtonText = Get("AdvisoryContinue"),
                XamlRoot = XamlRoot
            };
            _startupAdvisories = (dialog, list);
            await dialog.ShowAsync();
        }
        finally
        {
            _startupAdvisories = null;
            _dialogSemaphore.Release();
        }
    }

    private void ViewAdvisoryVersions_Click(object sender, RoutedEventArgs args)
    {
        var button = (HyperlinkButton)sender;
        var warning = (AdvisoryWarning)button.Tag;
        var details = new Flyout
        {
            Content = new ScrollViewer
            {
                MaxHeight = 300,
                MaxWidth = 360,
                Content = new TextBlock
                {
                    Text = CachedAdvisoryDetails(warning),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                }
            }
        };
        details.ShowAt(button);
    }

    private static string CachedAdvisoryDetails(AdvisoryWarning warning)
    {
        var advisory = warning.Advisory;
        var end = advisory.AffectedBefore ?? advisory.FixedVersion;
        var range = end is null
            ? Format("AdvisoryAffectedFrom", advisory.AffectedFrom)
            : Format("AdvisoryAffectedRange", advisory.AffectedFrom, end);
        var fix = advisory.FixedVersion is null
            ? Get("AdvisoryNoFix")
            : Format("AdvisoryFirstFix", advisory.FixedVersion);
        var installed = Format("AdvisoryInstalledVersion", AppEnvironmentHelper.GetSemanticApplicationVersion().ToFullString());
        return string.Join("\n", Format("AdvisoryIdentifier", advisory.Id), installed, range, fix);
    }

    private async void ViewAdvisoryLink_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: Uri url })
        {
            await ViewModel.OpenAdvisoryLinkAsync(url);
        }
    }
}
