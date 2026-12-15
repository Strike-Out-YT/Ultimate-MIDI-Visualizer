using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NAudio.Midi;

namespace MidiVisualizer;

public partial class MainWindow : Window
{
    private MidiIn? _midiIn;
    private readonly SoundEngine _soundEngine;
    private readonly MidiSessionManager _sessionManager = new();
    private bool _isBorderless;

    public MainWindow()
    {
        InitializeComponent();
        _soundEngine = new SoundEngine();
        Visualizer.SoundEngine = _soundEngine;
        Visualizer.DoubleClickRequested += (_, _) => SetBorderless(!_isBorderless);
        SoundFontLabel.Text = _soundEngine.ActiveSoundFontName;
        LoadMidiDevices();
        Closed += (_, _) =>
        {
            DisposeMidi();
            _soundEngine.Dispose();
        };
    }

    private void LoadMidiDevices()
    {
        DisposeMidi();
        MidiDeviceCombo.Items.Clear();

        int count = MidiIn.NumberOfDevices;
        if (count == 0)
        {
            MidiDeviceCombo.Items.Add(new ComboBoxItem { Content = "No MIDI devices", Tag = -1 });
            MidiDeviceCombo.SelectedIndex = 0;
            UpdateMidiStatus(false, "No MIDI Device");
            return;
        }

        for (int i = 0; i < count; i++)
        {
            var info = MidiIn.DeviceInfo(i);
            MidiDeviceCombo.Items.Add(new ComboBoxItem { Content = info.ProductName, Tag = i });
        }

        MidiDeviceCombo.SelectedIndex = 0;
    }

    private void ConnectMidiDevice(int deviceIndex)
    {
        DisposeMidi();
        if (deviceIndex < 0)
        {
            UpdateMidiStatus(false, "No MIDI Device");
            return;
        }

        try
        {
            _midiIn = new MidiIn(deviceIndex);
            _midiIn.MessageReceived += OnMidiMessageReceived;
            _midiIn.ErrorReceived += (_, e) =>
            {
                Dispatcher.Invoke(() => UpdateMidiStatus(false, $"MIDI Error: {e.MidiEvent}"));
            };
            _midiIn.Start();
            UpdateMidiStatus(true, MidiIn.DeviceInfo(deviceIndex).ProductName);
        }
        catch (NAudio.MmException mmEx) when (mmEx.Result == NAudio.MmResult.MemoryAllocationError)
        {
            UpdateMidiStatus(false, "MIDI device in use by another app (close browser/DAW & click ↻)");
        }
        catch (Exception ex)
        {
            UpdateMidiStatus(false, $"Failed: {ex.Message}");
        }
    }

    private void OnMidiMessageReceived(object? sender, MidiInMessageEventArgs e)
    {
        if (_sessionManager.IsRecording)
        {
            _sessionManager.RecordRawMessage(e.RawMessage);
        }

        if (e.MidiEvent is NoteOnEvent noteOn)
        {
            if (noteOn.Velocity > 0)
            {
                _soundEngine.NoteOn(noteOn.NoteNumber, noteOn.Velocity);
                Dispatcher.BeginInvoke(() => Visualizer.NoteOn(noteOn.NoteNumber, noteOn.Velocity, playAudio: false));
            }
            else
            {
                _soundEngine.NoteOff(noteOn.NoteNumber);
                Dispatcher.BeginInvoke(() => Visualizer.NoteOff(noteOn.NoteNumber, playAudio: false));
            }
        }
        else if (e.MidiEvent is NoteEvent noteOff && noteOff.CommandCode == MidiCommandCode.NoteOff)
        {
            _soundEngine.NoteOff(noteOff.NoteNumber);
            Dispatcher.BeginInvoke(() => Visualizer.NoteOff(noteOff.NoteNumber, playAudio: false));
        }
        else if (e.MidiEvent is ControlChangeEvent cc)
        {
            _soundEngine.ControlChange((int)cc.Controller, cc.ControllerValue);
        }
    }

    private void UpdateMidiStatus(bool connected, string text)
    {
        MidiStatusDot.Fill = new SolidColorBrush(connected
            ? Color.FromRgb(0x4C, 0xD9, 0x64)
            : Color.FromRgb(0xE0, 0x5A, 0x5A));
        MidiStatusText.Text = text;
    }

    private void DisposeMidi()
    {
        if (_midiIn is null) return;
        try
        {
            _midiIn.Stop();
            _midiIn.Dispose();
        }
        catch
        {
            // Ignore cleanup errors on device disconnect
        }
        _midiIn = null;
    }

    private void MidiDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MidiDeviceCombo.SelectedItem is ComboBoxItem item && item.Tag is int index)
            ConnectMidiDevice(index);
    }

    private void RefreshMidi_Click(object sender, RoutedEventArgs e) => LoadMidiDevices();

    private void KeyRangeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || KeyRangeCombo.SelectedItem is not ComboBoxItem item) return;
        if (int.TryParse(item.Tag?.ToString(), out int keyCount))
        {
            Visualizer.SetKeyRange(keyCount);
        }
    }
    private void StyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || StyleCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<VisualStyle>(item.Tag?.ToString(), out var style))
        {
            Visualizer.VisualStyle = style;
            ColorPanel.Visibility = style is VisualStyle.Solid or VisualStyle.SolidParticles
                ? Visibility.Visible
                : Visibility.Collapsed;
            RgbSpeedPanel.Visibility = style is VisualStyle.Rgb or VisualStyle.RgbParticles or VisualStyle.Neon
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void ColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || ColorCombo.SelectedItem is not ComboBoxItem item) return;
        if (item.Tag is string hex && ColorConverter.ConvertFromString(hex) is Color color)
            Visualizer.SolidColor = color;
    }

    private void RgbSpeedCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || RgbSpeedCombo.SelectedItem is not ComboBoxItem item) return;
        if (double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
            Visualizer.RgbSpeed = speed;
    }

    private void KeyStyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || KeyStyleCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<KeyStyle>(item.Tag?.ToString(), out var keyStyle))
            Visualizer.KeyStyle = keyStyle;
    }

    private void ShowKeysCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (Visualizer is not null)
            Visualizer.ShowKeys = ShowKeysCheck.IsChecked == true;
    }

    private void TransparentCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (Visualizer is null || RootBorder is null) return;
        bool transparent = TransparentCheck.IsChecked == true;
        Visualizer.IsTransparent = transparent;
        RootBorder.Background = transparent
            ? Brushes.Transparent
            : (Brush)FindResource("BgDarkBrush");
        RootBorder.BorderThickness = transparent ? new Thickness(0) : new Thickness(1);
    }

    private void SoundCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_soundEngine is not null)
            _soundEngine.IsEnabled = SoundCheck.IsChecked == true;
    }

    private void LoadSf2_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select a SoundFont (.sf2) File",
            Filter = "SoundFont Files (*.sf2)|*.sf2|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                _soundEngine.LoadSoundFont(dialog.FileName);
                SoundFontLabel.Text = _soundEngine.ActiveSoundFontName;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not load SoundFont:\n{ex.Message}", "SoundFont Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    // --- Record & Falling-Note MIDI Playback ---

    private void RecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_sessionManager.IsRecording)
        {
            _sessionManager.StartRecording();
            RecordButton.Content = "■ Stop Rec";
            RecordButton.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x55, 0x55));
        }
        else
        {
            RecordButton.Content = "● Rec";
            RecordButton.ClearValue(ForegroundProperty);

            var saveDialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save Recorded MIDI Performance",
                Filter = "MIDI File (*.mid)|*.mid",
                FileName = $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}.mid"
            };

            if (saveDialog.ShowDialog() == true)
            {
                try
                {
                    _sessionManager.StopAndSaveRecording(saveDialog.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Could not save MIDI recording:\n{ex.Message}", "MIDI Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                _sessionManager.CancelRecording();
            }
        }
    }

    private void LoadMidiButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select a MIDI File (.mid) for Tutorial Playback",
            Filter = "MIDI Files (*.mid;*.midi)|*.mid;*.midi|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                var notes = MidiSessionManager.LoadMidiFile(dialog.FileName);
                Visualizer.LoadPlaybackNotes(notes);
                PlayPauseButton.IsEnabled = true;
                StopPlaybackButton.IsEnabled = true;
                PlayPauseButton.Content = "❚❚ Pause";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not load MIDI file:\n{ex.Message}", "MIDI Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (Visualizer.IsPlayingBack)
        {
            Visualizer.PausePlayback();
            PlayPauseButton.Content = "▶ Play";
        }
        else
        {
            Visualizer.ResumePlayback();
            PlayPauseButton.Content = "❚❚ Pause";
        }
    }

    private void StopPlaybackButton_Click(object sender, RoutedEventArgs e)
    {
        Visualizer.StopPlayback();
        PlayPauseButton.Content = "▶ Play";
        PlayPauseButton.IsEnabled = false;
        StopPlaybackButton.IsEnabled = false;
    }

    private async void ExportMp4Button_Click(object sender, RoutedEventArgs e)
    {
        string? ffmpegPath = VideoExporter.FindFfmpeg();
        if (ffmpegPath is null)
        {
            MessageBox.Show(
                "FFmpeg (ffmpeg.exe) was not found on your PATH or next to MidiVisualizer.exe.\n\n" +
                "To enable 1080p MP4 export, install FFmpeg by running:\n" +
                "winget install Gyan.FFmpeg\n\n" +
                "Or download ffmpeg.exe and place it in the same folder as MidiVisualizer.exe.",
                "FFmpeg Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var openDialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select MIDI File to Render (1080p 60fps MP4)",
            Filter = "MIDI Files (*.mid;*.midi)|*.mid;*.midi|All Files (*.*)|*.*"
        };
        if (openDialog.ShowDialog() != true) return;

        var saveDialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Rendered MP4 Video",
            Filter = "MP4 Video (*.mp4)|*.mp4",
            FileName = Path.GetFileNameWithoutExtension(openDialog.FileName) + "_1080p.mp4"
        };
        if (saveDialog.ShowDialog() != true) return;

        ExportMp4Button.IsEnabled = false;
        var progress = new Progress<int>(pct => ExportMp4Button.Content = $"Rendering {pct}%...");

        try
        {
            await VideoExporter.ExportMp4Async(
                ffmpegPath,
                openDialog.FileName,
                saveDialog.FileName,
                _soundEngine,
                Visualizer.VisualStyle,
                Visualizer.SolidColor,
                Visualizer.RgbSpeed,
                Visualizer.KeyStyle,
                Visualizer.ShowKeys,
                Visualizer.KeyCount,
                progress);

            MessageBox.Show($"1080p MP4 exported successfully!\n{saveDialog.FileName}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Export failed:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ExportMp4Button.Content = "Export MP4...";
            ExportMp4Button.IsEnabled = true;
        }
    }

    // --- Borderless OBS Overlay Toggle & Window Chrome ---

    private void ToggleBorderless_Click(object sender, RoutedEventArgs e) => SetBorderless(!_isBorderless);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            SetBorderless(!_isBorderless);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _isBorderless)
        {
            SetBorderless(false);
            e.Handled = true;
        }
    }

    private void Visualizer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Allow dragging the window when in borderless mode if clicking above the piano keys
        if (_isBorderless && e.GetPosition(Visualizer).Y < Visualizer.ActualHeight - 50)
        {
            DragMove();
        }
    }

    private void SetBorderless(bool borderless)
    {
        _isBorderless = borderless;
        if (borderless)
        {
            TitleBarRow.Height = new GridLength(0);
            ControlsRow.Height = new GridLength(0);
            TitleBarBorder.Visibility = Visibility.Collapsed;
            ControlsBarBorder.Visibility = Visibility.Collapsed;
            RootBorder.CornerRadius = new CornerRadius(0);
            RootBorder.BorderThickness = new Thickness(0);
        }
        else
        {
            TitleBarRow.Height = new GridLength(38);
            ControlsRow.Height = GridLength.Auto;
            TitleBarBorder.Visibility = Visibility.Visible;
            ControlsBarBorder.Visibility = Visibility.Visible;
            RootBorder.CornerRadius = new CornerRadius(10);
            RootBorder.BorderThickness = TransparentCheck.IsChecked == true ? new Thickness(0) : new Thickness(1);
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            Maximize_Click(sender, e);
        else
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}