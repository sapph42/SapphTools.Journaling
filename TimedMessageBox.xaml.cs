using System.Windows;
using System.Windows.Threading;

namespace SapphTools.Journaling; 
/// <summary>
/// Interaction logic for TimedMessageBox.xaml
/// </summary>
public partial class TimedMessageBox : Window {
    private DispatcherTimer timer;
    public required string Message { get; init; }
    public string Caption { get; init; } = string.Empty;
    public MessageBoxButton Buttons { get; init; } = MessageBoxButton.OK;
    public MessageBoxImage Image { get; init; } = MessageBoxImage.None;
    public int Timeout { get; init; } = 5000;
    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;
    public TimedMessageBox() {
        InitializeComponent();
        timer = new() {
            Interval = TimeSpan.FromMilliseconds(Timeout),
        };
    }
    public void Panic() {
        Close();
    }
    private void Root_Closing(object sender, System.ComponentModel.CancelEventArgs e) {
        timer.Stop();
    }
    private void Root_Loaded(object sender, RoutedEventArgs e) {
        timer.Tick += Timer_Tick;
        timer.Start();
        Result = MessageBox.Show(this, Message, Caption, Buttons, Image);
        Close();
    }

    private void Timer_Tick(object? sender, EventArgs e) {
        Close();
    }
}