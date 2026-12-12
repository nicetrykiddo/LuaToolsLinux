using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.ComponentModel;
using LuaToolsGui.Services;
using LuaToolsGui.Services.GameData;

namespace LuaToolsGui.Views;

public sealed class AchievementEditorRow : ObservableObject
{
    private bool _unlocked;
    public AchievementInfo Info { get; }
    public string Title => Info.Name;
    public string ApiName => Info.ApiName;
    public string Detail => Info.Description + (Info.Protected ? " · Protected" : "");
    public bool CanEdit { get; }
    public AchievementEditorRow(AchievementInfo info, bool editable)
    {
        Info = info; _unlocked = info.Unlocked; CanEdit = editable && !info.Protected;
    }
    public bool Unlocked { get => _unlocked; set => SetProperty(ref _unlocked, value); }
}

public sealed class StatEditorRow : ObservableObject
{
    private string _valueText;
    public StatInfo Info { get; }
    public string Title => string.IsNullOrWhiteSpace(Info.Name) ? Info.ApiName : Info.Name;
    public string Detail => Info.ApiName +
        (Info.Protected ? " · Protected" : Info.IncrementOnly ? " · Increase only" : "");
    public bool CanEdit { get; }
    public StatEditorRow(StatInfo info, bool editable)
    {
        Info = info; CanEdit = editable && !info.Protected;
        _valueText = info.Value.ToString(info.IsFloat ? "R" : "0", CultureInfo.InvariantCulture);
    }
    public string ValueText { get => _valueText; set => SetProperty(ref _valueText, value); }
}

public partial class GameToolsDialog : Window
{
    private readonly GameStatsService _stats;
    private readonly PlaytimeService _playtime;
    private readonly long _appId;
    private readonly List<AchievementEditorRow> _achievementRows = [];
    private readonly List<StatEditorRow> _statRows = [];
    private bool _playtimeWritable;

    public GameToolsDialog(GameStatsService stats, PlaytimeService playtime, long appId, string name)
    {
        _stats = stats;
        _playtime = playtime;
        _appId = appId;
        InitializeComponent();
        GameTitle.Text = name + " · " + appId;
        Opened += (_, _) => Reload();
    }

    private void Reload()
    {
        bool editable = !SteamService.IsSteamRunning();
        Warning.Text = editable
            ? "Offline editing: a .bak of the original file is kept. Steam may resync local changes."
            : "Read-only while Steam runs. Close Steam completely, then reload before saving.";
        _achievementRows.Clear();
        _statRows.Clear();
        SaveStats.IsEnabled = false;
        _playtimeWritable = false;
        SavePlaytime.IsEnabled = false;
        PlaytimeMinutes.IsEnabled = false;
        try
        {
            var snapshot = _stats.Load(_appId);
            bool accountReady = snapshot.AccountId is not null;
            bool statsEditable = editable && accountReady && !snapshot.CloudRedirectManaged;
            _playtimeWritable = statsEditable;
            SavePlaytime.IsEnabled = statsEditable;
            PlaytimeMinutes.IsEnabled = statsEditable;
            foreach (var row in snapshot.Achievements)
                _achievementRows.Add(new AchievementEditorRow(row, statsEditable));
            foreach (var row in snapshot.Stats)
                _statRows.Add(new StatEditorRow(row, statsEditable));
            PlaytimeMinutes.Text = _playtime.GetMinutes(_appId)?.ToString(CultureInfo.InvariantCulture) ?? "";
            SaveStats.IsEnabled = statsEditable && snapshot.HasSchema;
            ApplySearch();
            Status.Text = !accountReady
                ? "No signed-in Steam account could be identified. No files will be changed."
                : snapshot.CloudRedirectManaged
                    ? "Showing Steam’s local data. CloudRedirect manages this game, so achievements, stats and playtime are read-only."
                : snapshot.HasSchema
                    ? _achievementRows.Count + " achievements, " + _statRows.Count + " stats"
                    : "Steam has no cached stats schema for this game.";
        }
        catch (Exception ex)
        {
            AchievementList.ItemsSource = null;
            StatList.ItemsSource = null;
            Status.Text = "Cannot read Steam stats: " + ex.Message;
        }
    }

    private void ApplySearch()
    {
        string query = AchievementSearch?.Text?.Trim() ?? "";
        AchievementList.ItemsSource = _achievementRows.Where(row =>
            query.Length == 0 || row.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.ApiName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        query = StatsSearch?.Text?.Trim() ?? "";
        StatList.ItemsSource = _statRows.Where(row =>
            query.Length == 0 || row.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Info.ApiName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void Search_Changed(object? sender, TextChangedEventArgs e)
    {
        if (AchievementList is not null && StatList is not null) ApplySearch();
    }
    private void Reload_Click(object? sender, RoutedEventArgs e) => Reload();

    private void SaveStats_Click(object? sender, RoutedEventArgs e)
    {
        if (SteamService.IsSteamRunning())
        {
            Status.Text = "Close Steam completely before saving.";
            return;
        }
        var achievements = _achievementRows.Where(x => x.CanEdit && x.Unlocked != x.Info.Unlocked)
            .ToDictionary(x => x.ApiName, x => x.Unlocked);
        var stats = new Dictionary<string, double>();
        foreach (var row in _statRows.Where(x => x.CanEdit))
        {
            bool parsed = double.TryParse(row.ValueText, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var value) ||
                double.TryParse(row.ValueText, NumberStyles.Float,
                    CultureInfo.CurrentCulture, out value);
            if (!parsed || !double.IsFinite(value) ||
                (!row.Info.IsFloat && (value != Math.Truncate(value) ||
                  value > int.MaxValue || value < int.MinValue)))
            {
                Status.Text = "Invalid value for " + row.Info.ApiName;
                return;
            }
            if (value != row.Info.Value) stats[row.Info.ApiName] = value;
        }
        if (achievements.Count + stats.Count == 0)
        {
            Status.Text = "No changes to save.";
            return;
        }
        SaveStats.IsEnabled = false;
        try
        {
            var result = _stats.SaveToFile(_appId, new GameStatsEdit(achievements, stats));
            if (result.Outcome == StatsSaveOutcome.SavedToFile)
            {
                Reload();
                Status.Text = "Saved. Original backed up; restart Steam to read new data.";
            }
            else Status.Text = result.Error ?? "Steam stats write failed.";
        }
        catch (Exception ex) { Status.Text = "Save failed: " + ex.Message; }
        finally { SaveStats.IsEnabled = !SteamService.IsSteamRunning() &&
            (_achievementRows.Any(a => a.CanEdit) || _statRows.Any(s => s.CanEdit)); }
    }

    private void SavePlaytime_Click(object? sender, RoutedEventArgs e)
    {
        if (SteamService.IsSteamRunning())
        {
            Status.Text = "Close Steam completely before saving.";
            return;
        }
        if (!int.TryParse(PlaytimeMinutes.Text, NumberStyles.None,
            CultureInfo.InvariantCulture, out int minutes) || minutes < 0)
        {
            Status.Text = "Enter a nonnegative whole number of minutes.";
            return;
        }
        SavePlaytime.IsEnabled = false;
        try
        {
            string? error = _playtime.SetMinutes(_appId, minutes);
            Status.Text = error ?? "Playtime saved with a backup. Restart Steam to read it.";
        }
        catch (Exception ex) { Status.Text = "Playtime save failed: " + ex.Message; }
        finally { SavePlaytime.IsEnabled = _playtimeWritable && !SteamService.IsSteamRunning(); }
    }
}
