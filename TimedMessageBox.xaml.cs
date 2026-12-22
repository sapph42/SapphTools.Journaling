using System.Windows;
using System.Windows.Threading;

namespace SapphTools.Journaling; 
/// <summary>
/// Interaction logic for TimedMessageBox.xaml
/// </summary>
public partial class TimedMessageBox : Window {
    public required string Message { get; init; }
    public string Caption { get; init; } = string.Empty;
    public MessageBoxButton Buttons { get; init; } = MessageBoxButton.OK;
    public MessageBoxImage Image { get; init; } = MessageBoxImage.None;
    public int Timeout { get; init; } = 5000;
    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;
    public TimedMessageBox() {
        InitializeComponent();
    }
    public void Panic() {
        Close();
    }
    private void Root_Loaded(object sender, RoutedEventArgs e) {
        DispatcherTimer t = new() {
            Interval = TimeSpan.FromMilliseconds(Timeout),
        };
        t.Tick += Timer_Tick;
        t.Start();
        Result = MessageBox.Show(Message, Caption, Buttons, Image);
    }

    private void Timer_Tick(object? sender, EventArgs e) {
        Dispatcher.Invoke(new(Close));
    }
}
