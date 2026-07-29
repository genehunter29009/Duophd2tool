using System.ComponentModel.Composition;
using System.Windows;

namespace Duophd2tool {
    [Export(typeof(ResourceDictionary))]
    public partial class Options : ResourceDictionary {
        public Options() {
            InitializeComponent();   // ← this line is required
        }
    }
}