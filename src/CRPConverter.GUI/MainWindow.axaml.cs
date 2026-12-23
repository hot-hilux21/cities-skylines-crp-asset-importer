using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CRPConverter.Core;
using CRPConverter.Core.Models;
using CRPConverter.Core.Parsers;
using CoreConverter = CRPConverter.Core.CRPConverter;

namespace CRPConverter.GUI;

public partial class MainWindow : Window
{
    private string? _selectedCrpPath;
    private bool _busy;
    private readonly List<CheckBox> _assetChecks = new();

    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? initialFile)
    {
        InitializeComponent();

        DropZone.PointerPressed += OnDropZonePressed;
        DropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        DropZone.AddHandler(DragDrop.DropEvent, OnDrop);
        BrowseOutputButton.Click += OnBrowseOutput;
        ConvertButton.Click += OnConvert;
        OpenOutputButton.Click += OnOpenOutput;
        SelectAllButton.Click += (_, _) => SetAllAssets(true);
        SelectNoneButton.Click += (_, _) => SetAllAssets(false);
        OutputBox.TextChanged += (_, _) => UpdateConvertButton();

        if (!string.IsNullOrEmpty(initialFile)) SelectCrpFile(initialFile);
    }

    private string? _lastOutputDirectory;

    private void OnOpenOutput(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_lastOutputDirectory) || !Directory.Exists(_lastOutputDirectory)) return;
        Process.Start(new ProcessStartInfo { FileName = _lastOutputDirectory, UseShellExecute = true });
    }

    private async void OnDropZonePressed(object? sender, PointerPressedEventArgs e) => await PickCrpFile();

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer?.Formats?.Contains(DataFormat.File) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var path = e.DataTransfer?.TryGetFiles()?
            .Select(f => f.TryGetLocalPath())
            .FirstOrDefault(p => p != null && p.EndsWith(".crp", StringComparison.OrdinalIgnoreCase));
        if (path != null) SelectCrpFile(path);
    }

    private async Task PickCrpFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select a Cities: Skylines asset",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Cities: Skylines asset") { Patterns = new[] { "*.crp" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*.*" } }
            }
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) SelectCrpFile(path);
    }

    private async void SelectCrpFile(string path)
    {
        _selectedCrpPath = path;
        DropTitle.Text = Path.GetFileName(path);
        FileInfoText.Text = "Reading asset...";
        if (string.IsNullOrWhiteSpace(OutputBox.Text))
            OutputBox.Text = Path.Combine(Path.GetDirectoryName(path) ?? ".", "CRP_Output");
        UpdateConvertButton();

        try
        {
            var parser = new CRPParser();
            var crp = await Task.Run(() => parser.Parse(path));
            var meshes = parser.GetMeshes(crp).Count();
            var textures = parser.GetTextures(crp).Count();
            var materials = parser.GetMaterials(crp).Count();
            FileInfoText.Text = $"{meshes} meshes · {textures} textures · {materials} materials · {crp.Header.Assets.Count} assets";
            PopulateAssetList(crp);
            AddLog($"Loaded {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            FileInfoText.Text = "Could not read this file.";
            AddLog($"ERROR: {ex.Message}");
        }
    }

    private async void OnBrowseOutput(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select output folder",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        OutputBox.Text = path;
        UpdateConvertButton();
    }

    private void PopulateAssetList(CRPFile crp)
    {
        AssetPanel.Children.Clear();
        _assetChecks.Clear();

        foreach (var asset in crp.Header.Assets)
        {
            var checkbox = new CheckBox
            {
                Content = $"{asset.Type}  {Shorten(asset.Name, 64)}",
                IsChecked = true,
                FontSize = 12,
                Tag = asset.Checksum
            };
            ToolTip.SetTip(checkbox, asset.Name);
            AssetPanel.Children.Add(checkbox);
            _assetChecks.Add(checkbox);
        }
    }

    private void SetAllAssets(bool selected)
    {
        foreach (var checkbox in _assetChecks) checkbox.IsChecked = selected;
    }

    private static string Shorten(string value, int max) =>
        string.IsNullOrEmpty(value) ? "(unnamed)" : value.Length <= max ? value : value[..max] + "…";

    private void UpdateConvertButton()
    {
        ConvertButton.IsEnabled = !_busy &&
                                  !string.IsNullOrWhiteSpace(_selectedCrpPath) &&
                                  !string.IsNullOrWhiteSpace(OutputBox.Text);
    }

    private async void OnConvert(object? sender, RoutedEventArgs e)
    {
        if (_busy || _selectedCrpPath == null || string.IsNullOrWhiteSpace(OutputBox.Text)) return;

        var content = ExportContent.None;
        if (MeshesCheck.IsChecked == true) content |= ExportContent.Meshes;
        if (TexturesCheck.IsChecked == true) content |= ExportContent.Textures;
        if (MaterialsCheck.IsChecked == true) content |= ExportContent.Materials;
        if (OtherCheck.IsChecked == true) content |= ExportContent.OtherAssets;

        if (content == ExportContent.None)
        {
            AddLog("Nothing selected to extract.");
            return;
        }

        var format = FormatCombo.SelectedIndex switch
        {
            1 => ModelFormat.Obj,
            2 => ModelFormat.Both,
            _ => ModelFormat.Glb
        };

        var options = new ConversionOptions
        {
            Content = content,
            Format = format,
            ExportPreviewTextures = PreviewTexturesCheck.IsChecked == true
        };

        var excluded = _assetChecks
            .Where(c => c.IsChecked != true && c.Tag is string checksum && !string.IsNullOrEmpty(checksum))
            .Select(c => (string)c.Tag!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (excluded.Count > 0) options.ExcludedChecksums = excluded;

        SetBusy(true);
        LogList.Items.Clear();
        TexturePanel.Children.Clear();
        PreviewCountText.Text = "";
        ConversionProgress.Value = 0;
        StatusText.Foreground = Brush.Parse("#8B93A1");
        AddLog($"Converting {Path.GetFileName(_selectedCrpPath)}...");

        var converter = new CoreConverter();
        converter.StatusChanged += (_, status) => Dispatcher.UIThread.Post(() => AddLog(status));

        var progress = new System.Progress<ConverterProgressEventArgs>(p =>
        {
            ConversionProgress.Value = p.Progress;
            StatusText.Text = p.Status;
        });

        try
        {
            var crpPath = _selectedCrpPath;
            var outputDir = OutputBox.Text!;
            var result = await Task.Run(() => converter.Convert(crpPath, outputDir, options, progress));

            foreach (var warning in result.Warnings) AddLog($"WARN: {warning}");
            foreach (var error in result.Errors) AddLog($"ERROR: {error}");

            if (result.Success)
            {
                _lastOutputDirectory = result.OutputDirectory;
                OpenOutputButton.IsVisible = true;
                StatusText.Text = $"Done - {result.Models.Count} models, {result.Textures.Count} textures";
                StatusText.Foreground = Brush.Parse("#4ADE80");
                ConversionProgress.Value = 100;
                AddLog($"Output: {result.OutputDirectory}");
                LoadTexturePreviews(result.Textures);
            }
            else
            {
                StatusText.Text = "Conversion finished with errors.";
                StatusText.Foreground = Brush.Parse("#F87171");
            }
        }
        catch (Exception ex)
        {
            AddLog($"ERROR: {ex.Message}");
            StatusText.Text = "Conversion failed.";
            StatusText.Foreground = Brush.Parse("#F87171");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void LoadTexturePreviews(IEnumerable<ExportedFile> textures)
    {
        var count = 0;
        foreach (var texture in textures)
        {
            if (count >= 80) break;
            if (!File.Exists(texture.OutputPath)) continue;

            try
            {
                using var stream = File.OpenRead(texture.OutputPath);
                var bitmap = Bitmap.DecodeToWidth(stream, 120);

                var image = new Image
                {
                    Source = bitmap,
                    Width = 104,
                    Height = 104,
                    Stretch = Stretch.Uniform
                };

                var label = new TextBlock
                {
                    Text = Path.GetFileNameWithoutExtension(texture.OutputPath),
                    Width = 112,
                    FontSize = 10,
                    Foreground = Brush.Parse("#8B93A1"),
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 30
                };

                var thumb = new Border
                {
                    Background = Brush.Parse("#10131A"),
                    CornerRadius = new Avalonia.CornerRadius(6),
                    Padding = new Avalonia.Thickness(4),
                    Child = image,
                    Margin = new Avalonia.Thickness(4, 4, 4, 2)
                };

                var item = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(2) };
                item.Children.Add(thumb);
                item.Children.Add(label);
                TexturePanel.Children.Add(item);
                count++;
            }
            catch
            {
                // preview is best effort; never fail a conversion over a thumbnail
            }
        }

        PreviewCountText.Text = count == 0 ? "no textures" : $"{count} texture{(count == 1 ? "" : "s")}";
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ConvertButton.Content = busy ? "Converting..." : "Convert";
        UpdateConvertButton();
    }

    private void AddLog(string message)
    {
        LogList.Items.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
        LogList.ScrollIntoView(LogList.Items.Count - 1);
    }
}
