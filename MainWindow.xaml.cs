using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace CsvTransformer
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private string _sourceFileName = "";
        public ObservableCollection<RowModel> Rows { get; } = new();

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;
        }

        #region UI Events

        private void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Filter = "CUT-Dateien (*.cut)|*.cut|CSV-Dateien (*.csv)|*.csv|Alle Dateien (*.*)|*.*",
                Title = "Eingabe-CSV auswählen"
            };
            if (ofd.ShowDialog() == true)
            {
                LoadCsv(ofd.FileName);
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (Rows.Count == 0) { SetStatus("Keine Daten zum Speichern."); return; }

            var sfd = new SaveFileDialog
            {
                Filter = "CSV-Dateien (*.csv)|*.csv",
                Title = "Ziel-CSV speichern",
                FileName = _sourceFileName + "_output.csv"
            };
            if (sfd.ShowDialog() == true)
            {
                try
                {
                    var csv = BuildOutputCsv();
                    File.WriteAllText(sfd.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                    SetStatus($"Gespeichert: {sfd.FileName}");
                }
                catch (Exception ex)
                {
                    SetStatus("Fehler beim Speichern: " + ex.Message);
                }
            }
        }

        private void ApplyGlobalsButton_Click(object sender, RoutedEventArgs e)
        {
            if (Rows.Count == 0) { SetStatus("Keine Daten geladen."); return; }

            int? gBasic = TryParseInt(BasicPatternBox.Text);
            int? gBasicRail = TryParseInt(BasicPatternRailBox.Text);
            int? gSlot = TryParseInt(SlotwidthBox.Text);
            int? gWidth = TryParseInt(WidthBox.Text);
            int? gRaw = TryParseInt(RawLengthBox.Text);
            int? gCount = TryParseInt(CountBox.Text);
            string? gComment = string.IsNullOrWhiteSpace(CommentBox.Text) ? null : CommentBox.Text.Trim();
            string? gPlate = string.IsNullOrWhiteSpace(PlateNameBox.Text) ? null : PlateNameBox.Text.Trim();
            string? gOrder = string.IsNullOrWhiteSpace(OrderNameBox.Text) ? null : OrderNameBox.Text.Trim();
            string? gPartNo = string.IsNullOrWhiteSpace(PartNoBox.Text) ? null : PartNoBox.Text.Trim();


            foreach (var r in Rows)
            {
                if (r.Type == "Duct")
                {
                    if (gBasic.HasValue) r.BasicPattern = gBasic;
                    if (gSlot.HasValue) r.Slotwidth = gSlot;
                }
                else if (r.Type == "Rail")
                {
                    if (gBasicRail.HasValue) r.BasicPattern = gBasicRail;
                    r.Slotwidth = 0;
                }

                if (gWidth.HasValue) r.Width = gWidth;
                if (gRaw.HasValue) r.RawLength = gRaw;
                if (gCount.HasValue) r.Count = gCount;
                if (!string.IsNullOrWhiteSpace(gPartNo)) r.PartNo = gPartNo;
                if (!string.IsNullOrWhiteSpace(gComment)) r.Comment = gComment;
                if (!string.IsNullOrWhiteSpace(gPlate)) r.PlateName = gPlate;
                if (!string.IsNullOrWhiteSpace(gOrder)) r.OrderName = gOrder;
            }

            SetStatus("Globale Werte angewendet.");
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    var path = files?.FirstOrDefault(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) ?? files?.FirstOrDefault();
                    if (!string.IsNullOrEmpty(path))
                        LoadCsv(path);
                }
            }
            catch (Exception ex)
            {
                SetStatus("Fehler beim Einlesen (Drag&Drop): " + ex.Message);
            }
        }

        #endregion

        #region CSV Kernlogik

        private void LoadCsv(string path)
        {
            _sourceFileName = Path.GetFileName(path);
            try
            {
                var lines = File.ReadAllLines(path, DetectEncoding(path));
                if (lines.Length <= 1) { SetStatus("CSV hat keine Daten."); return; }

                Rows.Clear();

                // Header
                //var header = SplitCsvLine(lines[0]);
                int idxDeviceTag = 0; // Array.IndexOf(header, "DeviceTag");
                int idxOrderName = 1; // Array.IndexOf(header, "OrderName");
                int idxType = 2; // Array.IndexOf(header, "Type");
                int idxPartNo = 3; // Array.IndexOf(header, "PartNo");
                int idxLength = 4; // Array.IndexOf(header, "Length");

                //if (idxDeviceTag < 0 || idxOrderName < 0 || idxType < 0 || idxPartNo < 0 || idxLength < 0)
                //    throw new Exception("Erforderliche Spalten fehlen (DeviceTag, OrderName, Type, PartNo, Length).");

                foreach (var line in lines.Skip(1))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var cols = SplitCsvLine(line);
                    //if (cols.Length < header.Length) continue;

                    string sDeviceTag = SafeGet(cols, idxDeviceTag);
                    string sOrderName = SafeGet(cols, idxOrderName);
                    string sType = SafeGet(cols, idxType);
                    string sPartNo = SafeGet(cols, idxPartNo);
                    string sLength = SafeGet(cols, idxLength);

                    int deviceTag = ParseDeviceTag(sDeviceTag);
                    string typeOut = MapType(sType);
                    int length = RoundToIntEven(ParseNumberFlexible(sLength));

                    // PartNo (Ziel)
                    string partNoOut = typeOut == "Part"
                        ? (string.IsNullOrWhiteSpace(PartNoBox.Text) ? "Part" : PartNoBox.Text.Trim())
                        : sPartNo;

                    // Width aus Quell-PartNo (erster Integer)
                    int? width = TryExtractWidthFromPartNo(sPartNo);

                    var row = new RowModel
                    {
                        PartNo = partNoOut,
                        DeviceTag = deviceTag,
                        BasicPattern = TryParseInt(BasicPatternBox.Text) ?? 50,
                        Slotwidth = TryParseInt(SlotwidthBox.Text) ?? 12,
                        Type = typeOut,
                        Width = width,
                        Length = length,
                        RawLength = TryParseInt(RawLengthBox.Text) ?? 2000,
                        Count = TryParseInt(CountBox.Text) ?? 1,
                        Comment = string.IsNullOrWhiteSpace(CommentBox.Text) ? string.Empty : CommentBox.Text.Trim(),
                        PlateName = string.IsNullOrWhiteSpace(PlateNameBox.Text) ? "Platte_1" : PlateNameBox.Text.Trim(),
                        OrderName = sOrderName,
                        SourceTypeRaw = sType,
                        SourcePartNo = sPartNo
                    };

                    // Globaler Width überschreibt, falls gesetzt
                    var gWidth = TryParseInt(WidthBox.Text);
                    if (gWidth.HasValue) row.Width = gWidth.Value;

                    Rows.Add(row);
                }

                SetStatus($"Geladen: {Path.GetFileName(path)} — {Rows.Count} Zeilen.");
            }
            catch (Exception ex)
            {
                SetStatus("Fehler beim Einlesen: " + ex.Message);
            }
        }

        private string BuildOutputCsv()
        {
            var sb = new StringBuilder();
            sb.AppendLine("PartNo;DeviceTag;BasicPattern;Slotwidth;Type;Width;Length;RawLength;Count;Comment;PlateName;OrderName");

            int? gBasic = TryParseInt(BasicPatternBox.Text);
            int? gSlot = TryParseInt(SlotwidthBox.Text);
            int? gWidth = TryParseInt(WidthBox.Text);
            int? gRaw = TryParseInt(RawLengthBox.Text);
            int? gCount = TryParseInt(CountBox.Text);
            string gComment = (CommentBox.Text ?? "").Trim();
            string gPlate = (PlateNameBox.Text ?? "").Trim();
            string gOrder = (OrderNameBox.Text ?? "").Trim();
            string gPartNo = (PartNoBox.Text ?? "").Trim();

            foreach (var r in Rows)
            {
                string partNo = r.PartNo;
                if (r.Type == "Duct" && !string.IsNullOrWhiteSpace(gPartNo))
                    partNo = gPartNo;

                int basic = r.BasicPattern ?? gBasic ?? 50;
                int slot = r.Slotwidth ?? gSlot ?? 12;
                int width = r.Width ?? gWidth ?? TryExtractWidthFromPartNo(r.SourcePartNo) ?? 0;
                int raw = r.RawLength ?? gRaw ?? 2000;
                int cnt = r.Count ?? gCount ?? 1;
                string comment = string.IsNullOrWhiteSpace(r.Comment) ? (string.IsNullOrWhiteSpace(gComment) ? string.Empty : gComment) : r.Comment;
                string plate = string.IsNullOrWhiteSpace(r.PlateName) ? (string.IsNullOrWhiteSpace(gPlate) ? "Platte_1" : gPlate) : r.PlateName;
                string orderName = string.IsNullOrWhiteSpace(r.OrderName) ? (string.IsNullOrWhiteSpace(gOrder) ? "Order_MC" : gOrder) : r.OrderName;

                sb.AppendLine(string.Join(";",
                    Csv(partNo),
                    r.DeviceTag.ToString(CultureInfo.InvariantCulture),
                    basic.ToString(CultureInfo.InvariantCulture),
                    slot.ToString(CultureInfo.InvariantCulture),
                    Csv(r.Type),
                    width.ToString(CultureInfo.InvariantCulture),
                    r.Length.ToString(CultureInfo.InvariantCulture),
                    raw.ToString(CultureInfo.InvariantCulture),
                    cnt.ToString(CultureInfo.InvariantCulture),
                    Csv(comment),
                    Csv(plate),
                    Csv(orderName) // <-- Ergänzt
                ));
            }

            return sb.ToString();
        }

        #endregion

        #region Helpers

        public event PropertyChangedEventHandler? PropertyChanged;
        private void SetStatus(string msg) => StatusText.Text = msg;

        private static string[] SplitCsvLine(string line)
        {
            // Einfaches Split, da Beispiele ohne Quotes sind.
            return line.Split(';');
        }

        private static string SafeGet(string[] arr, int idx) => (idx >= 0 && idx < arr.Length) ? arr[idx] : "";

        private static int ParseDeviceTag(string s)
        {
            // Letzte Ziffernfolge (z. B. "00.006" -> 6)
            var m = Regex.Match(s ?? "", @"(\d+)$");
            if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
                return val;
            return 0;
        }

        private static string MapType(string s)
        {
            s = (s ?? "").Trim().ToUpperInvariant();
            return s == "R" ? "Rail" : "Duct";
        }

        private static double ParseNumberFlexible(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0;
            s = s.Trim();

            if (double.TryParse(s, NumberStyles.Float, new CultureInfo("de-DE"), out double dd)) return dd;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double di)) return di;

            s = s.Replace(',', '.');
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double dx)) return dx;

            return 0;
        }

        private static int RoundToIntEven(double d) => (int)Math.Round(d, 0, MidpointRounding.ToEven);

        private static int? TryExtractWidthFromPartNo(string partNo)
        {
            if (string.IsNullOrWhiteSpace(partNo)) return null;
            var m = Regex.Match(partNo, @"(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int v)) return v;
            return null;
        }

        private static int? TryParseInt(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v;
            if (int.TryParse(s, NumberStyles.Integer, new CultureInfo("de-DE"), out v)) return v;
            return null;
        }

        private static string Csv(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            if (s.Contains(';') || s.Contains('"'))
            {
                s = s.Replace("\"", "\"\"");
                return $"\"{s}\"";
            }
            return s;
        }

        private static Encoding DetectEncoding(string path)
        {
            using var fs = File.OpenRead(path);
            if (fs.Length >= 3)
            {
                var bom = new byte[3];
                fs.Read(bom, 0, 3);
                if (bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF)
                    return new UTF8Encoding(true);
            }
            return new UTF8Encoding(false);
        }

        #endregion
    }

    // Zielmodell (in dieser Datei belassen, um nur 4 Dateien zu nutzen)
    public class RowModel : INotifyPropertyChanged
    {
        private string _partNo = "";
        private int _deviceTag;
        private int? _basicPattern;
        private int? _slotwidth;
        private string _type = "";
        private int? _width;
        private int _length;
        private int? _rawLength;
        private int? _count;
        private string _comment = "";
        private string _plateName = "";
        private string _orderName = "";

        public string PartNo { get => _partNo; set { _partNo = value; OnPropertyChanged(nameof(PartNo)); } }
        public int DeviceTag { get => _deviceTag; set { _deviceTag = value; OnPropertyChanged(nameof(DeviceTag)); } }
        public int? BasicPattern { get => _basicPattern; set { _basicPattern = value; OnPropertyChanged(nameof(BasicPattern)); } }
        public int? Slotwidth { get => _slotwidth; set { _slotwidth = value; OnPropertyChanged(nameof(Slotwidth)); } }
        public string Type { get => _type; set { _type = value; OnPropertyChanged(nameof(Type)); } }
        public int? Width { get => _width; set { _width = value; OnPropertyChanged(nameof(Width)); } }
        public int Length { get => _length; set { _length = value; OnPropertyChanged(nameof(Length)); } }
        public int? RawLength { get => _rawLength; set { _rawLength = value; OnPropertyChanged(nameof(RawLength)); } }
        public int? Count { get => _count; set { _count = value; OnPropertyChanged(nameof(Count)); } }
        public string Comment { get => _comment; set { _comment = value; OnPropertyChanged(nameof(Comment)); } }
        public string PlateName { get => _plateName; set { _plateName = value; OnPropertyChanged(nameof(PlateName)); } }
        public string OrderName { get => _orderName; set { _orderName = value; OnPropertyChanged(nameof(OrderName)); } }

        // Quellen-Info (intern)
        public string SourceTypeRaw { get; set; } = "";
        public string SourcePartNo { get; set; } = "";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
