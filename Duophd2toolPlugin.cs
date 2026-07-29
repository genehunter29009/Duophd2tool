using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NINA.Core.Utility;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Plugin;
using NINA.Plugin.Interfaces;
using NINA.Profile.Interfaces;
using Newtonsoft.Json;

namespace Duophd2tool {
    [Export(typeof(IPluginManifest))]
    public class Duophd2tool : PluginBase, INotifyPropertyChanged {
        private readonly IProfileService _profileService;
        private readonly IFilterWheelMediator _filterWheelMediator;
        private readonly Phd2Client _phd2 = new Phd2Client();
        private string? _lastFilter = null;
        private readonly DispatcherTimer _timer;
        private bool _isRunning = false;

        public ObservableCollection<FilterExposureSetting> FilterSettings { get; } = new();
        public ObservableCollection<string> LogEntries { get; } = new();

        public ICommand RefreshFilterListCommand { get; }
        public ICommand StartCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand ClearLogCommand { get; }

        public bool AutoStart {
            get => Properties.Settings.Default.AutoStart;
            set {
                Properties.Settings.Default.AutoStart = value;
                Properties.Settings.Default.Save();
                RaisePropertyChanged();
            }
        }

        public bool IsRunning {
            get => _isRunning;
            private set {
                _isRunning = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(StatusText));
            }
        }

        public string StatusText => IsRunning
            ? (_phd2.IsConnected ? "Running – connected to PHD2" : "Running – connecting…")
            : "Stopped";

        [ImportingConstructor]
        public Duophd2tool(IProfileService profileService, IFilterWheelMediator filterWheelMediator) {
            _profileService = profileService;
            _filterWheelMediator = filterWheelMediator;

            RefreshFilterListCommand = new RelayCommand(_ => RefreshFilterList());
            StartCommand = new RelayCommand(_ => Start(), _ => !IsRunning);
            StopCommand = new RelayCommand(_ => Stop(), _ => IsRunning);
            ClearLogCommand = new RelayCommand(_ => ClearLog());

            LoadSettings();
            RefreshFilterList();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _timer.Tick += (s, e) => CheckFilterChange();

            if (AutoStart) {
                AddLog("AutoStart is enabled – starting…");
                _ = StartAsync();
            } else {
                AddLog("Plugin loaded. AutoStart is off. Press Start to begin.");
            }
        }

        private async Task StartAsync() {
            if (IsRunning) return;

            IsRunning = true;
            AddLog("Starting…");

            try {
                await ConnectWithRetryAsync();
                if (_phd2.IsConnected) {
                    _timer.Start();
                    AddLog("Started. Watching for filter changes.");
                    // Apply current filter immediately
                    var info = _filterWheelMediator.GetInfo();
                    if (info?.SelectedFilter != null) {
                        _lastFilter = null; // force apply
                        ApplyExposureForFilter(info.SelectedFilter.Name);
                    }
                } else {
                    AddLog("ERROR: Could not connect to PHD2. Stopping.");
                    IsRunning = false;
                }
            } catch (Exception ex) {
                AddLog($"ERROR: {ex.Message}");
                IsRunning = false;
            }

            // Force command CanExecute refresh
            CommandManager.InvalidateRequerySuggested();
        }

        private void Start() {
            _ = StartAsync();
        }

        private void Stop() {
            if (!IsRunning) return;

            _timer.Stop();
            _phd2.Stop();
            IsRunning = false;
            _lastFilter = null;
            AddLog("Stopped.");
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task ConnectWithRetryAsync() {
            for (int i = 1; i <= 8; i++) {
                try {
                    await _phd2.StartAsync();
                    if (_phd2.IsConnected) {
                        AddLog($"Connected to PHD2 (attempt {i})");
                        return;
                    }
                } catch (Exception ex) {
                    AddLog($"Connect attempt {i} failed – {ex.Message}");
                }
                await Task.Delay(2000);
            }
            AddLog("ERROR: Could not establish connection to PHD2 after several attempts");
        }

        private void CheckFilterChange() {
            if (!IsRunning) return;

            try {
                // Reconnect if connection was lost
                if (!_phd2.IsConnected) {
                    AddLog("Connection lost – reconnecting…");
                    _ = ConnectWithRetryAsync();
                    return;
                }

                var info = _filterWheelMediator.GetInfo();
                if (info?.SelectedFilter == null) return;

                string current = info.SelectedFilter.Name;
                if (string.IsNullOrWhiteSpace(current)) return;

                if (string.Equals(current, _lastFilter, StringComparison.OrdinalIgnoreCase))
                    return;

                _lastFilter = current;
                AddLog($"Filter changed → {current}");
                ApplyExposureForFilter(current);
            } catch (Exception ex) {
                AddLog($"ERROR in filter check: {ex.Message}");
            }
        }

        private void ApplyExposureForFilter(string filterName) {
            var setting = FilterSettings.FirstOrDefault(f =>
                string.Equals(f.FilterName, filterName, StringComparison.OrdinalIgnoreCase));

            if (setting == null) {
                AddLog($"No exposure defined for filter '{filterName}'");
                return;
            }

            _ = ApplyExposureAsync(filterName, setting.ExposureSeconds);
        }

        private async Task ApplyExposureAsync(string filterName, double seconds) {
            try {
                if (!_phd2.IsConnected) {
                    await ConnectWithRetryAsync();
                    if (!_phd2.IsConnected) {
                        AddLog("ERROR: Cannot set exposure – not connected to PHD2");
                        return;
                    }
                }

                await _phd2.SetExposureAsync(seconds);
                AddLog($"PHD2 exposure set to {seconds:0.###}s for filter {filterName}");
            } catch (Exception ex) {
                AddLog($"ERROR setting exposure: {ex.Message}");
            }
        }

        public void RefreshFilterList() {
            Application.Current?.Dispatcher.Invoke(() => {
                var existing = FilterSettings.ToDictionary(
                    f => f.FilterName,
                    f => f.ExposureSeconds,
                    StringComparer.OrdinalIgnoreCase);

                foreach (var item in FilterSettings)
                    item.PropertyChanged -= FilterSetting_PropertyChanged;

                FilterSettings.Clear();

                var filters = _profileService.ActiveProfile?.FilterWheelSettings?.FilterWheelFilters;
                if (filters != null) {
                    foreach (var f in filters) {
                        double exp = existing.TryGetValue(f.Name, out var val) ? val : 2.0;
                        var setting = new FilterExposureSetting {
                            FilterName = f.Name,
                            ExposureSeconds = exp
                        };
                        setting.PropertyChanged += FilterSetting_PropertyChanged;
                        FilterSettings.Add(setting);
                    }
                }

                SaveSettings();
                AddLog($"Filter list refreshed ({FilterSettings.Count} filters)");
            });
        }

        private void FilterSetting_PropertyChanged(object? sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(FilterExposureSetting.ExposureSeconds)) {
                SaveSettings();
            }
        }

        private void LoadSettings() {
            try {
                string json = Properties.Settings.Default.FilterExposures;
                if (string.IsNullOrWhiteSpace(json)) return;

                var list = JsonConvert.DeserializeObject<ObservableCollection<FilterExposureSetting>>(json);
                if (list != null) {
                    FilterSettings.Clear();
                    foreach (var item in list) {
                        item.PropertyChanged += FilterSetting_PropertyChanged;
                        FilterSettings.Add(item);
                    }
                }
            } catch { }
        }

        public void SaveSettings() {
            try {
                Properties.Settings.Default.FilterExposures = JsonConvert.SerializeObject(FilterSettings);
                Properties.Settings.Default.Save();
            } catch (Exception ex) {
                AddLog($"ERROR saving settings: {ex.Message}");
            }
        }

        private void AddLog(string message) {
            string line = $"{DateTime.Now:HH:mm:ss}  {message}";
            Logger.Info($"Duophd2tool: {message}");

            Application.Current?.Dispatcher.Invoke(() => {
                LogEntries.Insert(0, line);          // newest at top
                while (LogEntries.Count > 200)       // keep last 200 lines
                    LogEntries.RemoveAt(LogEntries.Count - 1);
            });
        }

        private void ClearLog() {
            LogEntries.Clear();
        }

        public override Task Teardown() {
            Stop();
            SaveSettings();
            return base.Teardown();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void RaisePropertyChanged([CallerMemberName] string? name = null) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}