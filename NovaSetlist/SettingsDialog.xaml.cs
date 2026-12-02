using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NovaSetlist.ViewModels;

namespace NovaSetlist;

public partial class SettingsDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly double _originalOffset;

    public string NovaOneKey => NovaKeyBox.Password.Trim();
    public string SpreadsheetId => IdBox.Text;
    public string SongsTabName => SongsTabBox.Text;
    public string LeadersTabName => LeadersTabBox.Text;
    public string TimecodeDevice => TimecodeDeviceBox.SelectedItem as string ?? TimecodeViewModel.OffDevice;
    public string KeyDetectDevice => KeyDeviceBox.SelectedItem as string ?? KeyDetectViewModel.OffDevice;

    public bool SplEnabled => SplEnabledBox.IsChecked == true;
    public string SplDevice => SplDeviceBox.SelectedItem as string ?? SplViewModel.OffDevice;
    public bool SplFast => SplResponseBox.SelectedIndex == 1;
    public double SplYellowLevel => ParseLevel(SplYellowBox.Text, _vm.Spl.YellowFrom);
    public double SplRedLevel => ParseLevel(SplRedBox.Text, _vm.Spl.RedFrom);
    public SettingsDialog(MainViewModel vm)
    {
        InitializeComponent();
        Ui.Dwm.UseDarkTitleBar(this);
        _vm = vm;

        NovaKeyBox.Password = Services.NovaOneKeyStore.Key;
        IdBox.Text = vm.Config.SpreadsheetId == "PUT_ID_HERE" ? "" : vm.Config.SpreadsheetId;
        UpdateNovaOneUi();
        SongsTabBox.Text = vm.Config.SongsTab;
        LeadersTabBox.Text = vm.Config.LeadersTab;

        vm.Timecode.RefreshDevices();
        vm.KeyDetect.RefreshDevices();
        vm.Spl.RefreshDevices();
        TimecodeDeviceBox.ItemsSource = vm.Timecode.Devices;
        TimecodeDeviceBox.SelectedItem = vm.Timecode.SelectedDevice;
        KeyDeviceBox.ItemsSource = vm.KeyDetect.Devices;
        KeyDeviceBox.SelectedItem = vm.KeyDetect.SelectedDevice;

        SplEnabledBox.IsChecked = vm.Spl.IsEnabled;
        SplDeviceBox.ItemsSource = vm.Spl.Devices;
        SplDeviceBox.SelectedItem = vm.Spl.SelectedDevice;
        SplResponseBox.SelectedIndex = vm.Spl.FastResponse ? 1 : 0;
        SplYellowBox.Text = vm.Spl.YellowFrom.ToString("0.#", CultureInfo.CurrentCulture);
        SplRedBox.Text = vm.Spl.RedFrom.ToString("0.#", CultureInfo.CurrentCulture);

        // The offset applies LIVE so the meter can be calibrated against a reference
        // while this dialog is open; Cancel puts the original value back.
        _originalOffset = vm.Spl.Offset;
        SplOffsetBox.Text = vm.Spl.Offset.ToString("0.#", CultureInfo.CurrentCulture);

        UpdateGoogleUi();

        // Reopen on the page that was open last time (this run) — settings are usually
        // revisited to tweak the same thing.
        NavList.SelectedIndex = Math.Clamp(s_lastPage, 0, NavList.Items.Count - 1);
        Loaded += (_, _) => { if (NavList.SelectedIndex == 0) NovaKeyBox.Focus(); };
    }

    /// <summary>Sidebar page to open on: 0 Database, 1 Audio inputs, 2 SPL meter.</summary>
    private static int s_lastPage;

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = NavList.SelectedIndex;
        if (index < 0)
            return;
        s_lastPage = index;
        PageDatabase.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageAudio.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageSpl.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The Nova One line: connected (and as which key), or not; the copy button needs a key typed.</summary>
    private void UpdateNovaOneUi()
    {
        var typed = NovaKeyBox.Password.Trim();
        var saved = Services.NovaOneKeyStore.Key;
        NovaStatusText.Text = typed.Length == 0
            ? "No key: the Google Sheet below is used."
            : typed != saved ? "Press Save & sync to start using Nova One with this key."
            : _vm.NovaOneKeyName.Length > 0 ? $"Synced with Nova One as the key \"{_vm.NovaOneKeyName}\"."
            : "Key saved — Nova One hasn't answered yet (Refresh, or check the key).";
        ImportButton.IsEnabled = typed.Length > 0 && _vm.MasterSongCount > 0;
    }

    private void NovaKey_Changed(object sender, RoutedEventArgs e) => UpdateNovaOneUi();

    /// <summary>Copies the list Audio Buddy has now (the sheet's, usually) into Nova One with the key typed above, once
    /// per PC on the way over. Songs Nova One has already keep what's set there.</summary>
    private async void ImportToNovaOne_Click(object sender, RoutedEventArgs e)
    {
        var key = NovaKeyBox.Password.Trim();
        var songs = _vm.MasterSongCount;
        var leaders = _vm.Leaders.Count;
        var go = MessageBox.Show(this,
            $"Copy {songs} song{(songs == 1 ? "" : "s")} and {leaders} leader name{(leaders == 1 ? "" : "s")} to Nova One?\n\n" +
            "Songs Nova One doesn't have are added with their key, length, tempo and key-change details. Songs it already has get only the details they were missing. Nothing is removed from either side.",
            "Copy to Nova One", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (go != MessageBoxResult.OK)
            return;
        ImportButton.IsEnabled = false;
        NovaStatusText.Text = "Copying to Nova One…";
        try
        {
            var r = await _vm.ImportToNovaOneAsync(key);
            MessageBox.Show(this,
                $"Done. Added {r.Added}, filled in details on {r.Updated}, {r.Unchanged} already there; {r.LeadersAdded} leader name{(r.LeadersAdded == 1 ? "" : "s")} added.\n\n" +
                $"Nova One now has {r.Songs} song{(r.Songs == 1 ? "" : "s")}. Press Save & sync to start using it.",
                "Copy to Nova One", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            MessageBox.Show(this, ex.Message, "Copy to Nova One", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (IsLoaded) UpdateNovaOneUi();
        }
    }

    private void UpdateGoogleUi()
    {
        if (_vm.GoogleAuth.IsSignedIn)
        {
            var email = _vm.GoogleAuth.Email;
            GoogleStatusText.Text = email.Length > 0 ? $"Signed in as {email}" : "Signed in to Google";
            GoogleAuthButton.Content = "Sign out";
        }
        else
        {
            GoogleStatusText.Text = "Private sheet? Sign in to read it with your Google account.";
            GoogleAuthButton.Content = "Sign in with Google";
        }
    }

    private async void GoogleAuth_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.GoogleAuth.IsSignedIn)
        {
            _vm.GoogleAuth.SignOut();
            UpdateGoogleUi();
            return;
        }

        GoogleAuthButton.IsEnabled = false;
        GoogleStatusText.Text = "Waiting for the browser — approve access there…";
        try
        {
            await _vm.GoogleAuth.SignInAsync(_closing.Token);
            // Signed in: pull the sheet and push any edits that were waiting, whether or
            // not the user goes on to press Save & sync.
            _vm.RetrySheetWrites();
            _ = _vm.RefreshCommand.ExecuteAsync(null);
        }
        catch (OperationCanceledException)
        {
            return; // window closed mid sign-in — nothing to report
        }
        catch (Exception ex)
        {
            if (IsLoaded)
                MessageBox.Show(this, ex.Message, "Google sign-in", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            GoogleAuthButton.IsEnabled = true;
            UpdateGoogleUi();
        }
    }

    /// <summary>Cancels a sign-in still waiting on the browser when the window closes.</summary>
    private readonly System.Threading.CancellationTokenSource _closing = new();

    private static double ParseLevel(string text, double fallback)
    {
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var v) &&
            double.IsFinite(v))
            return Math.Clamp(v, 0, 140);
        return fallback;
    }

    private void SplOffsetUp_Click(object sender, RoutedEventArgs e)
    {
        _vm.Spl.OffsetUpCommand.Execute(null);
        SplOffsetBox.Text = _vm.Spl.Offset.ToString("0.#", CultureInfo.CurrentCulture);
    }

    private void SplOffsetDown_Click(object sender, RoutedEventArgs e)
    {
        _vm.Spl.OffsetDownCommand.Execute(null);
        SplOffsetBox.Text = _vm.Spl.Offset.ToString("0.#", CultureInfo.CurrentCulture);
    }

    private void SplOffset_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (double.TryParse(SplOffsetBox.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var v) &&
            double.IsFinite(v))
            _vm.Spl.Offset = Math.Clamp(v, -200, 200);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        new AboutDialog { Owner = this }.ShowDialog();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing.Cancel();
        if (DialogResult != true)
            _vm.Spl.Offset = _originalOffset; // cancelled — undo the live calibration trim
        base.OnClosed(e);
    }
}
