using System;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Media;
using Avalonia.Controls.Shapes;

namespace FluxionJS_AVEditor
{
    public partial class MainWindow : Window
    {
        // Engine state
        private string? _engineFolderPath;
        private EngineInfo? _engineInfo;
        private sealed record EngineInfo(string EngineName, string Version, string Codename, string License, string VersionFilePath);

        private const string ExpectedEngineName = "Fluxion Web Engine";
        private const string ExpectedVersion = "1.0.0";
        private const string ExpectedCodename = "Fluxion-Js";
        private const string ExpectedLicense = "MIT/Apache-2.0";

        private static readonly string EngineFolderPathConfigFile = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluxionJsSceneEditor",
            "engineFolderPath.txt");

        // Viewport/camera state
        private const double DefaultTargetWidth = 1920;
        private const double DefaultTargetHeight = 1080;
        private bool _showGrid = true;
        private double _gridSpacingPx = 64;
        private double _viewCamX;
        private double _viewCamY;
        private double _viewCamZoom = 1.0;
        private bool _isPanning;
        private Point _panStartCanvasPoint;

        public MainWindow()
        {
            InitializeComponent();
            // Restore engine folder (optional)
            var stored = TryLoadEngineFolderPath();
            if (!string.IsNullOrWhiteSpace(stored))
            {
                try
                {
                    ApplyEngineSelection(stored);
                }
                catch
                {
                    _engineFolderPath = null;
                    _engineInfo = null;
                    var tb = this.FindControl<TextBlock>("EngineFolderPathTextBlock");
                    if (tb != null) tb.Text = "(none)";
                }
            }
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            // Initialize grid visibility from checkbox, if present
            var showGrid = this.FindControl<CheckBox>("ShowGridCheckBox");
            _showGrid = showGrid?.IsChecked ?? true;
            RefreshOverlays();
        }

        private void ProjectTreeView_MouseDoubleClick(object? sender, TappedEventArgs e) { }

        // Toolbar / menu
        private void NewSceneButton_Click(object? sender, RoutedEventArgs e) { }
        private void ExportButton_Click(object? sender, RoutedEventArgs e) { }
        private void OpenProjectFolderButton_Click(object? sender, RoutedEventArgs e) { }
        private void OpenEngineFolderButton_Click(object? sender, RoutedEventArgs e)
        {
            // Settings window calls public helper; keep for backward compatibility
            ChooseEngineFolder();
        }
        private void EngineInfoButton_Click(object? sender, RoutedEventArgs e)
        {
            ShowEngineInfo();
        }
        private void StartEngineButton_Click(object? sender, RoutedEventArgs e)
        {
            StartEngine();
        }
        private void SettingsButton_Click(object? sender, RoutedEventArgs e)
        {
            var win = new SettingsWindow
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            win.ShowDialog(this);
        }
        private void ThemeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (sender is not ComboBox combo) return;

            Application.Current!.RequestedThemeVariant =
                combo.SelectedIndex == 0 ? ThemeVariant.Dark : ThemeVariant.Light;
        }

        // Public helpers for Settings window
        public void OpenEngineFolder()
        {
            ChooseEngineFolder();
        }
        public void ShowEngineInfo()
        {
            if (_engineInfo == null)
            {
                // Show simple info dialog
                ShowInfoDialog("No engine selected.", "Engine Info");
                return;
            }

            var msg =
                $"ENGINE_NAME = \"{_engineInfo.EngineName}\"\n" +
                $"VERSION = \"{_engineInfo.Version}\"\n" +
                $"CODENAME = \"{_engineInfo.Codename}\"\n" +
                $"LICENSE = \"{_engineInfo.License}\"\n\n" +
                $"File: {_engineInfo.VersionFilePath}";
            ShowInfoDialog(msg, "Engine Info");
        }
        public void StartEngine()
        {
            if (string.IsNullOrWhiteSpace(_engineFolderPath) || _engineInfo == null)
            {
                ShowInfoDialog("Select a valid engine folder first.", "Start Engine");
                return;
            }
            ShowInfoDialog("Engine start is not wired yet.", "Start Engine");
        }
        public string EngineFolderPathText
        {
            get
            {
                var tb = this.FindControl<TextBlock>("EngineFolderPathTextBlock");
                return tb?.Text ?? string.Empty;
            }
            set
            {
                var tb = this.FindControl<TextBlock>("EngineFolderPathTextBlock");
                if (tb is not null) tb.Text = value;
            }
        }

        private static string? TryLoadEngineFolderPath()
        {
            try
            {
                if (!File.Exists(EngineFolderPathConfigFile))
                    return null;
                var text = File.ReadAllText(EngineFolderPathConfigFile).Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            catch
            {
                return null;
            }
        }

        private static void TrySaveEngineFolderPath(string? path)
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(EngineFolderPathConfigFile);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir!);
                File.WriteAllText(EngineFolderPathConfigFile, path ?? string.Empty);
            }
            catch { }
        }

        private static bool TryParsePyStringAssignment(string line, string expectedKey, out string value)
        {
            value = string.Empty;
            if (string.IsNullOrWhiteSpace(line))
                return false;

            var trimmed = line.Trim();
            if (!trimmed.StartsWith(expectedKey + " ", StringComparison.Ordinal) &&
                !trimmed.StartsWith(expectedKey + "=", StringComparison.Ordinal))
                return false;

            var eq = trimmed.IndexOf('=');
            if (eq < 0)
                return false;

            var rhs = trimmed[(eq + 1)..].Trim();
            if (rhs.Length < 2)
                return false;

            var quote = rhs[0];
            if (quote != '"' && quote != '\'')
                return false;

            var end = rhs.IndexOf(quote, 1);
            if (end < 0)
                return false;

            value = rhs.Substring(1, end - 1);
            return true;
        }

        private static EngineInfo ValidateAndLoadEngineInfo(string engineFolderPath)
        {
            if (string.IsNullOrWhiteSpace(engineFolderPath) || !Directory.Exists(engineFolderPath))
                throw new InvalidOperationException("Engine folder does not exist.");

            var versionFile = System.IO.Path.Combine(engineFolderPath, "version.py");
            if (!File.Exists(versionFile))
                throw new InvalidOperationException("Engine folder is invalid: missing version.py.");

            var lines = File.ReadAllLines(versionFile);

            string? engineName = null;
            string? version = null;
            string? codename = null;
            string? license = null;

            foreach (var line in lines)
            {
                if (engineName == null && TryParsePyStringAssignment(line, "ENGINE_NAME", out var v1))
                    engineName = v1;
                else if (version == null && TryParsePyStringAssignment(line, "VERSION", out var v2))
                    version = v2;
                else if (codename == null && TryParsePyStringAssignment(line, "CODENAME", out var v3))
                    codename = v3;
                else if (license == null && TryParsePyStringAssignment(line, "LICENSE", out var v4))
                    license = v4;
            }

            if (!string.Equals(engineName, ExpectedEngineName, StringComparison.Ordinal) ||
                !string.Equals(version, ExpectedVersion, StringComparison.Ordinal) ||
                !string.Equals(codename, ExpectedCodename, StringComparison.Ordinal) ||
                !string.Equals(license, ExpectedLicense, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Engine folder is invalid: version.py does not match expected Fluxion engine metadata.");
            }

            return new EngineInfo(engineName!, version!, codename!, license!, versionFile);
        }

        private void ApplyEngineSelection(string? engineFolderPath)
        {
            if (string.IsNullOrWhiteSpace(engineFolderPath))
                throw new InvalidOperationException("No engine folder selected.");

            var info = ValidateAndLoadEngineInfo(engineFolderPath);
            _engineFolderPath = engineFolderPath;
            _engineInfo = info;
            TrySaveEngineFolderPath(_engineFolderPath);
            EngineFolderPathText = _engineFolderPath;
        }

        private async void ChooseEngineFolder()
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Select Fluxion engine folder (contains version.py)"
            };
            var selected = await dlg.ShowAsync(this);
            if (!string.IsNullOrWhiteSpace(selected))
            {
                try
                {
                    ApplyEngineSelection(selected);
                }
                catch (Exception ex)
                {
                    ShowInfoDialog(ex.Message, "Invalid Engine Folder");
                    EngineFolderPathText = "(none)";
                }
            }
        }

        private async void ShowInfoDialog(string message, string title)
        {
            var dlg = new Window
            {
                Title = title,
                Width = 420,
                Height = 220,
                Background = this.Background,
                Foreground = this.Foreground,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            var btn = new Button { Content = "OK", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Width = 80, Margin = new Thickness(0, 12, 0, 0) };
            btn.Click += (_, __) => dlg.Close();
            panel.Children.Add(btn);
            dlg.Content = panel;
            await dlg.ShowDialog(this);
        }

        // ===== Viewport helpers =====
        private (double x, double y, double w, double h, double scale) GetViewportFor(double canvasW, double canvasH)
        {
            var (targetW, targetH) = GetTargetResolution();
            var scale = Math.Min(canvasW / targetW, canvasH / targetH);
            if (!double.IsFinite(scale) || scale <= 0) scale = 1;
            var viewW = targetW * scale;
            var viewH = targetH * scale;
            var viewX = (canvasW - viewW) / 2.0;
            var viewY = (canvasH - viewH) / 2.0;
            return (viewX, viewY, viewW, viewH, scale);
        }

        private (double x, double y, double w, double h, double scale) GetSceneViewport()
        {
            var gizmo = this.FindControl<Canvas>("GizmoCanvas");
            var w = gizmo?.Bounds.Width ?? 0;
            var h = gizmo?.Bounds.Height ?? 0;
            return GetViewportFor(w, h);
        }

        private (double x, double y, double w, double h, double scale) GetViewport()
        {
            return GetSceneViewport();
        }

        private Point WorldToScenePoint(double worldX, double worldY)
        {
            var (vx, vy, _, _, scale) = GetSceneViewport();
            var localX = (worldX - _viewCamX) * _viewCamZoom;
            var localY = (worldY - _viewCamY) * _viewCamZoom;
            return new Point(vx + localX * scale, vy + localY * scale);
        }

        private Size WorldToSceneSize(double worldW, double worldH)
        {
            var (_, _, _, _, scale) = GetSceneViewport();
            return new Size((worldW * _viewCamZoom) * scale, (worldH * _viewCamZoom) * scale);
        }

        private Point SceneToWorldPoint(Point scenePt)
        {
            var (vx, vy, _, _, scale) = GetSceneViewport();
            var localX = (scenePt.X - vx) / scale;
            var localY = (scenePt.Y - vy) / scale;
            var worldX = _viewCamX + localX / _viewCamZoom;
            var worldY = _viewCamY + localY / _viewCamZoom;
            return new Point(worldX, worldY);
        }

        private (double worldDx, double worldDy) SceneDeltaToWorldDelta(double dxPx, double dyPx)
        {
            var (_, _, _, _, scale) = GetSceneViewport();
            var worldDx = (dxPx / scale) / _viewCamZoom;
            var worldDy = (dyPx / scale) / _viewCamZoom;
            return (worldDx, worldDy);
        }

        private (double targetW, double targetH) GetTargetResolution()
        {
            var wText = this.FindControl<TextBox>("TargetWidthTextBox")?.Text;
            var hText = this.FindControl<TextBox>("TargetHeightTextBox")?.Text;
            var w = ParseDoubleSafe(wText);
            var h = ParseDoubleSafe(hText);
            if (w <= 0) w = DefaultTargetWidth;
            if (h <= 0) h = DefaultTargetHeight;
            return (w, h);
        }

        private static double ParseDoubleSafe(string? s)
        {
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
            return 0;
        }

        private void RefreshOverlays()
        {
            DrawGrid();
            DrawRulers();
            // DrawGizmo(); // Gizmo not yet ported
        }

        private void DrawGrid()
        {
            var grid = this.FindControl<Canvas>("GridCanvas");
            var gizmo = this.FindControl<Canvas>("GizmoCanvas");
            if (grid == null || gizmo == null) return;

            grid.Children.Clear();
            if (!_showGrid) return;

            var canvasW = gizmo.Bounds.Width;
            var canvasH = gizmo.Bounds.Height;
            if (!double.IsFinite(canvasW) || !double.IsFinite(canvasH) || canvasW <= 0 || canvasH <= 0)
                return;

            var (vx, vy, vw, vh, _) = GetSceneViewport();

            var topLeftWorld = SceneToWorldPoint(new Point(0, 0));
            var bottomRightWorld = SceneToWorldPoint(new Point(canvasW, canvasH));

            var left = Math.Floor(Math.Min(topLeftWorld.X, bottomRightWorld.X) / _gridSpacingPx) * _gridSpacingPx;
            var right = Math.Ceiling(Math.Max(topLeftWorld.X, bottomRightWorld.X) / _gridSpacingPx) * _gridSpacingPx;
            var top = Math.Floor(Math.Min(topLeftWorld.Y, bottomRightWorld.Y) / _gridSpacingPx) * _gridSpacingPx;
            var bottom = Math.Ceiling(Math.Max(topLeftWorld.Y, bottomRightWorld.Y) / _gridSpacingPx) * _gridSpacingPx;

            var minorStroke = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            var majorStroke = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));

            for (var x = left; x <= right; x += _gridSpacingPx)
            {
                var p1 = WorldToScenePoint(x, top);
                var p2 = WorldToScenePoint(x, bottom);
                var isMajor = ((int)(x / _gridSpacingPx) % 10) == 0;
                grid.Children.Add(new Line
                {
                    StartPoint = new Point(p1.X, p1.Y),
                    EndPoint = new Point(p2.X, p2.Y),
                    Stroke = isMajor ? majorStroke : minorStroke,
                    StrokeThickness = 1,
                    IsHitTestVisible = false
                });
            }

            for (var y = top; y <= bottom; y += _gridSpacingPx)
            {
                var p1 = WorldToScenePoint(left, y);
                var p2 = WorldToScenePoint(right, y);
                var isMajor = ((int)(y / _gridSpacingPx) % 10) == 0;
                grid.Children.Add(new Line
                {
                    StartPoint = new Point(p1.X, p1.Y),
                    EndPoint = new Point(p2.X, p2.Y),
                    Stroke = isMajor ? majorStroke : minorStroke,
                    StrokeThickness = 1,
                    IsHitTestVisible = false
                });
            }

            var rect = new Rectangle
            {
                Width = vw,
                Height = vh,
                Stroke = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)),
                StrokeThickness = 1,
                Fill = Brushes.Transparent,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(rect, vx);
            Canvas.SetTop(rect, vy);
            grid.Children.Add(rect);
        }

        private void DrawRulers()
        {
            var top = this.FindControl<Canvas>("RulerTopCanvas");
            var left = this.FindControl<Canvas>("RulerLeftCanvas");
            var gizmo = this.FindControl<Canvas>("GizmoCanvas");
            if (top == null || left == null || gizmo == null) return;

            top.Children.Clear();
            left.Children.Clear();

            var canvasW = gizmo.Bounds.Width;
            var canvasH = gizmo.Bounds.Height;
            if (!double.IsFinite(canvasW) || !double.IsFinite(canvasH) || canvasW <= 0 || canvasH <= 0)
                return;

            var (_, _, _, _, scale) = GetSceneViewport();

            var topLeftWorld = SceneToWorldPoint(new Point(0, 0));
            var bottomRightWorld = SceneToWorldPoint(new Point(canvasW, canvasH));

            var tickWorld = _gridSpacingPx;
            var tickPx = tickWorld * _viewCamZoom * scale;
            if (tickPx < 25) tickWorld *= 2;
            if (tickPx > 150) tickWorld /= 2;

            var xStart = Math.Floor(Math.Min(topLeftWorld.X, bottomRightWorld.X) / tickWorld) * tickWorld;
            var xEnd = Math.Ceiling(Math.Max(topLeftWorld.X, bottomRightWorld.X) / tickWorld) * tickWorld;
            var yStart = Math.Floor(Math.Min(topLeftWorld.Y, bottomRightWorld.Y) / tickWorld) * tickWorld;
            var yEnd = Math.Ceiling(Math.Max(topLeftWorld.Y, bottomRightWorld.Y) / tickWorld) * tickWorld;

            for (var x = xStart; x <= xEnd; x += tickWorld)
            {
                var p = WorldToScenePoint(x, topLeftWorld.Y);
                var lx = p.X;
                top.Children.Add(new Line { StartPoint = new Point(lx, 24), EndPoint = new Point(lx, 16), Stroke = Brushes.White, StrokeThickness = 1, Opacity = 0.6, IsHitTestVisible = false });
                var label = new TextBlock { Text = ((int)x).ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White, FontSize = 10, Opacity = 0.7, IsHitTestVisible = false };
                Canvas.SetLeft(label, lx + 2);
                Canvas.SetTop(label, 2);
                top.Children.Add(label);
            }

            for (var y = yStart; y <= yEnd; y += tickWorld)
            {
                var p = WorldToScenePoint(topLeftWorld.X, y);
                var ly = p.Y;
                left.Children.Add(new Line { StartPoint = new Point(24, ly), EndPoint = new Point(16, ly), Stroke = Brushes.White, StrokeThickness = 1, Opacity = 0.6, IsHitTestVisible = false });
                var label = new TextBlock { Text = ((int)y).ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White, FontSize = 10, Opacity = 0.7, IsHitTestVisible = false };
                Canvas.SetLeft(label, 2);
                Canvas.SetTop(label, ly + 2);
                left.Children.Add(label);
            }
        }

        // Left panel
        private void RefreshProjectButton_Click(object? sender, RoutedEventArgs e) { }
        private void ProjectTreeView_KeyDown(object? sender, KeyEventArgs e) { }

        private void AddElementButton_Click(object? sender, RoutedEventArgs e) { }
        private void AddSpriteMenuItem_Click(object? sender, RoutedEventArgs e) { }
        private void AddAnimatedSpriteMenuItem_Click(object? sender, RoutedEventArgs e) { }
        private void AddTextMenuItem_Click(object? sender, RoutedEventArgs e) { }
        private void AddAudioMenuItem_Click(object? sender, RoutedEventArgs e) { }
        private void AddClickableMenuItem_Click(object? sender, RoutedEventArgs e) { }
        private void HierarchyTreeView_SelectedItemChanged(object? sender, SelectionChangedEventArgs e) { }

        // Center panel
        private void ZoomSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
        {
            _viewCamZoom = e.NewValue;
            RefreshOverlays();
        }
        private void CenterCameraButton_Click(object? sender, RoutedEventArgs e)
        {
            _viewCamX = 0;
            _viewCamY = 0;
            RefreshOverlays();
        }
        private void ShowGridCheckBox_Changed(object? sender, RoutedEventArgs e)
        {
            _showGrid = (sender as CheckBox)?.IsChecked ?? true;
            RefreshOverlays();
        }
        private void GridSpacingTextBox_LostFocus(object? sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                var v = ParseDoubleSafe(tb.Text);
                if (v > 2) _gridSpacingPx = v;
                tb.Text = _gridSpacingPx.ToString(CultureInfo.InvariantCulture);
                RefreshOverlays();
            }
        }

        private void EditorCanvas_MouseWheel(object? sender, PointerWheelEventArgs e)
        {
            var gizmo = this.FindControl<Canvas>("GizmoCanvas");
            gizmo?.Focus();
            var mouse = e.GetPosition(gizmo);
            var before = SceneToWorldPoint(mouse);
            var delta = e.Delta.Y;
            var factor = delta > 0 ? 1.1 : 1.0 / 1.1;
            var slider = this.FindControl<Slider>("ZoomSlider");
            var min = slider?.Minimum ?? 0.25;
            var max = slider?.Maximum ?? 3.0;
            var newZoom = Math.Clamp(_viewCamZoom * factor, min, max);
            if (Math.Abs(newZoom - _viewCamZoom) < 1e-9)
                return;

            _viewCamZoom = newZoom;
            var after = SceneToWorldPoint(mouse);
            _viewCamX += (before.X - after.X);
            _viewCamY += (before.Y - after.Y);
            if (slider != null) slider.Value = _viewCamZoom;
            RefreshOverlays();
            e.Handled = true;
        }
        private void EditorCanvas_MouseDown(object? sender, PointerPressedEventArgs e)
        {
            var gizmo = this.FindControl<Canvas>("GizmoCanvas");
            gizmo?.Focus();
            var props = e.GetCurrentPoint(gizmo).Properties;
            if (props.IsMiddleButtonPressed)
            {
                _isPanning = true;
                _panStartCanvasPoint = e.GetPosition(gizmo);
                e.Handled = true;
            }
        }
        private void EditorCanvas_MouseUp(object? sender, PointerReleasedEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                e.Handled = true;
            }
        }
        private void EditorCanvas_MouseMove(object? sender, PointerEventArgs e)
        {
            if (_isPanning)
            {
                var gizmo = this.FindControl<Canvas>("GizmoCanvas");
                var p = e.GetPosition(gizmo);
                var dx = p.X - _panStartCanvasPoint.X;
                var dy = p.Y - _panStartCanvasPoint.Y;
                _panStartCanvasPoint = p;
                var (worldDx, worldDy) = SceneDeltaToWorldDelta(dx, dy);
                _viewCamX -= worldDx;
                _viewCamY -= worldDy;
                RefreshOverlays();
            }
        }
        private void EditorCanvas_KeyDown(object? sender, KeyEventArgs e)
        {
            const double stepPixels = 40;
            double dxPx = 0, dyPx = 0;
            switch (e.Key)
            {
                case Key.Left:
                case Key.A:
                    dxPx = -stepPixels; break;
                case Key.Right:
                case Key.D:
                    dxPx = stepPixels; break;
                case Key.Up:
                case Key.W:
                    dyPx = -stepPixels; break;
                case Key.Down:
                case Key.S:
                    dyPx = stepPixels; break;
                default:
                    return;
            }
            var (worldDx, worldDy) = SceneDeltaToWorldDelta(dxPx, dyPx);
            _viewCamX -= worldDx;
            _viewCamY -= worldDy;
            RefreshOverlays();
            e.Handled = true;
        }

        // Properties panel
        private void PropTextBox_LostFocus(object? sender, RoutedEventArgs e) { }
        private void OpacitySlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e) { }
        private void AnimationsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e) { }
        private void RemoveAnimationButton_Click(object? sender, RoutedEventArgs e) { }
        private void AddAnimationButton_Click(object? sender, RoutedEventArgs e) { }
        private void FramesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e) { }
        private void AddFrameButton_Click(object? sender, RoutedEventArgs e) { }
        private void RemoveFrameButton_Click(object? sender, RoutedEventArgs e) { }
        private void FrameValueTextBox_LostFocus(object? sender, RoutedEventArgs e) { }
        private void AnimationPropTextBox_LostFocus(object? sender, RoutedEventArgs e) { }
        private void AnimationPropCheckBox_Changed(object? sender, RoutedEventArgs e) { }
        private void PropTextColorTextBox_TextChanged(object? sender, TextChangedEventArgs e) { }
        private void ColorSwatchButton_Click(object? sender, RoutedEventArgs e) { }
        private void RemoveElementButton_Click(object? sender, RoutedEventArgs e) { }
        private void PropCheckBox_Changed(object? sender, RoutedEventArgs e) { }
    }
}