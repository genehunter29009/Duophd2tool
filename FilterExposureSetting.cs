using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Duophd2tool {
    public class FilterExposureSetting : INotifyPropertyChanged {
        private string _filterName = string.Empty;
        private double _exposureSeconds = 2.0;

        public string FilterName {
            get => _filterName;
            set { _filterName = value; RaisePropertyChanged(); }
        }

        public double ExposureSeconds {
            get => _exposureSeconds;
            set { _exposureSeconds = value; RaisePropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void RaisePropertyChanged([CallerMemberName] string? name = null) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}