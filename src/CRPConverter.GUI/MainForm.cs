using System.Diagnostics;
using CRPConverter.Core;

namespace CRPConverter.GUI;

public partial class MainForm : Form
{
    private string? _selectedCrpPath;
    private string? _outputPath;
    private Panel _dropPanel = null!;
    private Label _dropLabel = null!;
    private Label _fileNameLabel = null!;
    private TextBox _outputPathTextBox = null!;
    private Button _browseButton = null!;
    private Button _convertButton = null!;
    private Label _statusLabel = null!;
    private ProgressBar _progressBar = null!;
    private ListBox _logListBox = null!;

    public MainForm()
    {
        InitializeUI();
        SetupEventHandlers();
    }

    private void InitializeUI()
    {
        this.Text = "CRP to OBJ Converter - Cities Skylines";
        this.Size = new Size(700, 550);
        this.MinimumSize = new Size(600, 450);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = Color.FromArgb(30, 30, 30);
        this.ForeColor = Color.White;
        this.Font = new Font("Segoe UI", 10F);

        var titleLabel = new Label
        {
            Text = "CRP to OBJ Converter",
            Font = new Font("Segoe UI", 18F, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 180, 255),
            Location = new Point(20, 15),
            AutoSize = true
        };

        var subtitleLabel = new Label
        {
            Text = "Cities Skylines Asset Extractor",
            Font = new Font("Segoe UI", 10F),
            ForeColor = Color.FromArgb(150, 150, 150),
            Location = new Point(22, 45),
            AutoSize = true
        };

        _dropPanel = new Panel
        {
            BackColor = Color.FromArgb(45, 45, 45),
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(20, 75),
            Size = new Size(660, 180),
            AllowDrop = true
        };

        _dropLabel = new Label
        {
            Text = "Drop .crp file here\r\n\r\nor click to browse",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 12F),
            ForeColor = Color.FromArgb(180, 180, 180),
            Location = new Point(0, 50),
            Size = new Size(656, 126),
            Cursor = Cursors.Hand
        };

        _fileNameLabel = new Label
        {
            Text = "",
            TextAlign = ContentAlignment.BottomLeft,
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(0, 200, 100),
            Location = new Point(4, 4),
            Size = new Size(650, 20),
            Visible = false
        };

        _dropPanel.Controls.Add(_dropLabel);
        _dropPanel.Controls.Add(_fileNameLabel);

        var outputLabel = new Label
        {
            Text = "Output Folder:",
            Location = new Point(20, 270),
            AutoSize = true
        };

        _outputPathTextBox = new TextBox
        {
            Location = new Point(20, 292),
            Size = new Size(520, 30),
            Font = new Font("Segoe UI", 10F),
            BackColor = Color.FromArgb(60, 60, 60),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _browseButton = new Button
        {
            Text = "Browse...",
            Location = new Point(550, 290),
            Size = new Size(130, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(60, 60, 60),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };

        _convertButton = new Button
        {
            Text = "Convert",
            Location = new Point(20, 340),
            Size = new Size(660, 45),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 150, 255),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Enabled = false
        };

        var statusGroupLabel = new Label
        {
            Text = "Status:",
            Location = new Point(20, 400),
            AutoSize = true
        };

        _statusLabel = new Label
        {
            Text = "Ready",
            Location = new Point(70, 400),
            AutoSize = true,
            ForeColor = Color.FromArgb(150, 150, 150)
        };

        _progressBar = new ProgressBar
        {
            Location = new Point(20, 425),
            Size = new Size(660, 25),
            Style = ProgressBarStyle.Continuous,
            BackColor = Color.FromArgb(50, 50, 50),
            ForeColor = Color.FromArgb(0, 180, 255)
        };

        _logListBox = new ListBox
        {
            Location = new Point(20, 458),
            Size = new Size(660, 80),
            BackColor = Color.FromArgb(35, 35, 35),
            ForeColor = Color.FromArgb(200, 200, 200),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 9F),
            HorizontalScrollbar = true
        };

        this.Controls.AddRange(new Control[]
        {
            titleLabel, subtitleLabel, _dropPanel, outputLabel, 
            _outputPathTextBox, _browseButton, _convertButton,
            statusGroupLabel, _statusLabel, _progressBar, _logListBox
        });
    }

    private void SetupEventHandlers()
    {
        _dropPanel.DragEnter += DropPanel_DragEnter;
        _dropPanel.DragDrop += DropPanel_DragDrop;
        _dropLabel.Click += DropLabel_Click;
        _browseButton.Click += BrowseButton_Click;
        _convertButton.Click += ConvertButton_Click;
    }

    private void DropPanel_DragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[]?)e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0 && files[0].EndsWith(".crp", StringComparison.OrdinalIgnoreCase))
            {
                e.Effect = DragDropEffects.Copy;
                _dropPanel.BackColor = Color.FromArgb(60, 60, 60);
                _dropLabel.ForeColor = Color.FromArgb(0, 200, 255);
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }
    }

    private void DropPanel_DragDrop(object? sender, DragEventArgs e)
    {
        _dropPanel.BackColor = Color.FromArgb(45, 45, 45);
        _dropLabel.ForeColor = Color.FromArgb(180, 180, 180);

        if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[]?)e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0 && files[0].EndsWith(".crp", StringComparison.OrdinalIgnoreCase))
            {
                SelectCrpFile(files[0]);
            }
        }
    }

    private void DropLabel_Click(object? sender, EventArgs e)
    {
        using var openFileDialog = new OpenFileDialog
        {
            Filter = "CRP Files (*.crp)|*.crp|All Files (*.*)|*.*",
            Title = "Select CRP File"
        };

        if (openFileDialog.ShowDialog() == DialogResult.OK)
        {
            SelectCrpFile(openFileDialog.FileName);
        }
    }

    private void SelectCrpFile(string path)
    {
        _selectedCrpPath = path;
        var fileName = Path.GetFileName(path);
        _fileNameLabel.Text = fileName;
        _fileNameLabel.Visible = true;
        _dropLabel.Text = fileName;
        _dropLabel.Font = new Font("Segoe UI", 10F);
        AddLog($"Selected: {fileName}");
        UpdateConvertButtonState();
    }

    private void BrowseButton_Click(object? sender, EventArgs e)
    {
        using var folderDialog = new FolderBrowserDialog
        {
            Description = "Select Output Folder",
            UseDescriptionForTitle = true
        };

        if (folderDialog.ShowDialog() == DialogResult.OK)
        {
            _outputPath = folderDialog.SelectedPath;
            _outputPathTextBox.Text = _outputPath;
            AddLog($"Output folder: {_outputPath}");
            UpdateConvertButtonState();
        }
    }

    private void UpdateConvertButtonState()
    {
        _convertButton.Enabled = !string.IsNullOrEmpty(_selectedCrpPath) && 
                                  !string.IsNullOrEmpty(_outputPath) &&
                                  File.Exists(_selectedCrpPath);
    }

    private async void ConvertButton_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_selectedCrpPath) || string.IsNullOrEmpty(_outputPath))
            return;

        _convertButton.Enabled = false;
        _logListBox.Items.Clear();
        _progressBar.Value = 0;
        AddLog("Starting conversion...");

        var converter = new Core.CRPConverter();

        converter.StatusChanged += (s, status) =>
        {
            this.BeginInvoke(new Action(() => AddLog(status)));
        };

        try
        {
            var progress = new Progress<ConverterProgressEventArgs>(e =>
            {
                _progressBar.Value = Math.Min(100, Math.Max(0, e.Progress));
                _statusLabel.Text = e.Status;
            });

            var result = await Task.Run(() => converter.Convert(_selectedCrpPath, _outputPath, progress));

            if (result.Success)
            {
                _statusLabel.Text = $"Success! {result.ExportedMeshes.Count} meshes, {result.ExportedTextures.Count} textures exported.";
                _statusLabel.ForeColor = Color.FromArgb(0, 200, 100);
                AddLog("Conversion completed successfully!");
                
                var outputDir = Path.Combine(_outputPath, result.CRPFile!.FileName);
                AddLog($"Output: {outputDir}");
            }
            else
            {
                _statusLabel.Text = "Conversion completed with errors.";
                _statusLabel.ForeColor = Color.FromArgb(255, 100, 100);
                foreach (var error in result.Errors)
                {
                    AddLog($"ERROR: {error}");
                }
            }
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Error during conversion.";
            _statusLabel.ForeColor = Color.FromArgb(255, 100, 100);
            AddLog($"ERROR: {ex.Message}");
        }
        finally
        {
            _convertButton.Enabled = true;
        }
    }

    private void AddLog(string message)
    {
        var timestamp = DateTime.Now.ToString("HH:mm:ss");
        _logListBox.Items.Add($"[{timestamp}] {message}");
        _logListBox.TopIndex = _logListBox.Items.Count - 1;
    }
}
