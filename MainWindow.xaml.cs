using SapphTools.Credential;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace SapphTools.Journaling;
public partial class MainWindow : Window, INotifyPropertyChanged {
    private enum LogoutReason {
        UserRequested,
        ApplicationClosing,
        WorkstationLocked,
        Timeout,
        OsShutdown
    }
    private const int NotifyForThisSession = 0;
    private const int SessionChangeMessage = 0x02b1;
    private const int QueryEndSessionMessage = 0x0011;
    private const int EndSessionMessage = 0x0016;
    private const long EndSessionLogoffParam = 0x80000000L;
    private const int SessionLockParam = 0x7;
    private const string WelcomeMessage = """
{\rtf1\ansi\ansicpg1252\deff0\nouicompat\deflang1033{\fonttbl{\f0\fnil\fcharset0 Segoe UI Variable Display;}}
{\*\generator Riched20 10.0.26100}\viewkind4\uc1 
\pard\b\f0\fs32 Secure Journaling Application\b0\fs24\par
\par
Welcome to the secure journaling application! If you've used this application before, 
just Login from the Session menu to open your journal.\par
\par
\b\fs28 Zero Trust Journaling\b0\fs24\par
\par
We want you to feel safe and secure journaling in this application, 
so here is how the application works, and how it protects your journal.\par
\par
1. If you do not have a journal, you create one by logging in. No one needs to give you a login; 
choose any username and any password you like, and as long as it doesn't conflict with another user's username, 
your journal is instantly created.\par
2. Your journal is saved as a SQLite database. 
The name of this database file is a SHA-256 hash derived from your username. 
This makes it substantially more difficult (but not cryptographically impossible) to associate a file with a username.\par
3. Your journal is encrypted with AES-256 encryption, using your password as the basis for the encryption key.\par
4. If you Logout from the Session menu, or close the application, your journal is saved and encrypted.\line\par
\b\fs28 Warning\b0\fs24\par
\par
Note: This level of privacy comes with a cost. There is no key escrow, no centralized database, and no password recovery. 
No one can decrypt your journal without the username and password used to create it. 
This means if you lose your username or password, your journal will become inaccessible.  
If this happens, you can create a new journal simply by logging in with a new username and password.\par
}
""";

    private Session? _session;
    private Journal? _journal => _session?.Journal;
    private readonly DispatcherTimer _timer = new();
    private readonly WindowInteropHelper _helper;
    private bool _locking = false;
    private TimedMessageBox? msgBox;
    internal JournalEntry? _activeEntry = null;

    [MemberNotNullWhen(true, nameof(_session), nameof(_journal))]
    internal bool HasJournal => _session is not null && _journal is not null;

    protected bool EnableRaisingEvents {
        get;
        set {
            if (value == field) {
                return;
            }
            if (value) {
                field = RegisterSessionNotification(_helper.Handle, NotifyForThisSession);
            } else {
                field = !UnregisterSessionNotification(_helper.Handle);
            }
        }
    }

    public ReadOnlyJournal Entries {
        get;
        private set {
            if (ReferenceEquals(field, value)) {
                return;
            }
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Entries)));
        }
    } = ReadOnlyJournal.Empty;
    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow() {
        InitializeComponent();
        Rtf.RichText = WelcomeMessage;
        JournalMenu.IsEnabled = false;
        LogoutMenu.IsEnabled = false;
        _timer.Interval = new(0, 1, 0);
        _timer.Tick += (s, e) => {
            SaveEntry();
        };
        _helper = new(this);
    }

    internal bool AskForCreation() {
        msgBox = new() {
            Message = "No journal exists associated with that credential. Create a new one?",
            Caption = "Existing journal not found",
            Buttons = MessageBoxButton.YesNo,
            Image = MessageBoxImage.Question
        };
        _ = msgBox.ShowDialog();
        return msgBox.Result == MessageBoxResult.Yes;
    }

    private void Root_Closing(object sender, CancelEventArgs e) {
        e.Cancel = !TryLogout(LogoutReason.ApplicationClosing);
        if (!e.Cancel) {
            EnableRaisingEvents = false;
        }
    }
    private void Root_SourceInitialized(object sender, EventArgs e) {
        HwndSource source = HwndSource.FromHwnd(_helper.Handle);
        source.AddHook(new HwndSourceHook(WndProc));
    }
    private void DeleteEntry_Click(object sender, RoutedEventArgs e) {
        if (HasJournal && _activeEntry is not null) {
            msgBox = new() {
                Message = "Are you sure? This action cannot be undone.",
                Caption = "Confirm Journal Entry Deletion",
                Buttons = MessageBoxButton.YesNoCancel,
                Image = MessageBoxImage.Warning,
                Timeout = 10_000
            };
            _ = msgBox.ShowDialog();
            if (msgBox.Result != MessageBoxResult.Yes) {
                return;
            }
            _journal.Remove(_activeEntry);
            _activeEntry = null;
            Rtf.RichText = string.Empty;
            Rtf.IsUndoEnabled = false;
            Rtf.IsUndoEnabled = true;
            DeleteEntry.IsEnabled = false;
        }
    }
    private void JournalList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) {
        Session? session = _session;
        if (session is null || Entries.Count == 0 || JournalList.SelectedItem is not JournalEntry entry) {
            return;
        }
        SaveEntry();
        if (_locking || !ReferenceEquals(session, _session)) {
            return;
        }
        _activeEntry = entry;
        Rtf.RichText = _activeEntry.Content;
        Rtf.IsUndoEnabled = false;
        Rtf.IsUndoEnabled = true;
    }
    private void Login_Click(object sender, RoutedEventArgs e) {
        try {
            _session = new(this);
        } catch (OperationCanceledException) {
            return;
        } catch (CredentialException ex) {
            if (ex.Reason == CredentialExceptionReason.NoUsername) {
                msgBox = new() {
                    Message = "You must enter a username!",
                };
                _ = msgBox.ShowDialog();
                return;
            } else if (ex.Reason == CredentialExceptionReason.BadPassword) {
                msgBox = new() {
                    Message = "Unable to decrypt a journal with that username/password combo.",
                };
                _ = msgBox.ShowDialog();
                return;
            } else {
                msgBox = new() {
                    Message = "An error processing your login occured. Try restarting the application and trying again.",
                };
                _ = msgBox.ShowDialog();
                return;
            }
        }
        if (_session.IsValid) {
            _session.PropertyChanged += Session_PropertyChanged;
            JournalMenu.IsEnabled = true;
            LoginMenu.IsEnabled = false;
            LogoutMenu.IsEnabled = true;
            Entries = _journal?.ToReadOnlyJournal() ?? ReadOnlyJournal.Empty;
            Rtf.IsUndoEnabled = true;
            Rtf.RichText = "";
            EnableRaisingEvents = true;
        } else {
            _session = null;
        }
    }
    private void Logout_Click(object? sender, RoutedEventArgs e) {
        TryLogout(LogoutReason.UserRequested);
    }
    private void NewEntry_Click(object sender, RoutedEventArgs e) {
        SaveEntry();
        _activeEntry = null;
        Rtf.RichText = string.Empty;
        Rtf.IsUndoEnabled = false;
        Rtf.IsUndoEnabled = true;
        DeleteEntry.IsEnabled = false;
    }
    private void OnTerminateSession(LogoutReason reason) {
        if (_locking) {
            return;
        }
        _locking = true;
        Cover.Visibility = Visibility.Visible;
        SensitiveArea.Visibility = Visibility.Hidden;
        try {
            _timer.Stop();
            msgBox?.Panic();
        } catch { }
        _ = TryLogout(reason);
    }
    private void Rtf_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) {
        if (Rtf.RichText == WelcomeMessage || Rtf.IsNullOrWhiteSpace) {
            _timer.Stop();
        } else {
            _timer.Start();
        }
    }
    private void SaveEntry() {
        if (!HasJournal) {
            return;
        }
        DateTime now = DateTime.Now;
        if (_activeEntry is null) {
            if (!Rtf.IsNullOrWhiteSpace) {
                _activeEntry = new(now, now, Rtf.RichText);
                _journal.Add(_activeEntry);
            }
        } else if (Rtf.RichText != _activeEntry.Content) {
            _activeEntry.Content = Rtf.RichText ?? string.Empty;
        }
        DeleteEntry.IsEnabled = true;
    }
    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (!_locking && e.PropertyName == nameof(Session.LastException) && _session?.LastException is not null) {
            msgBox = new() {
                Message = $"An error occurred during the last operation:\r\n{_session.LastException.Message}",
                Caption = "Exception!",
                Buttons = MessageBoxButton.OK,
                Image = MessageBoxImage.Error,
                Timeout = 10_000
            };
            _ = msgBox.ShowDialog();
            _session?.LastException = null;
        }
    }
    private bool TryLogout(LogoutReason reason) {
        SaveEntry();
        bool continueLogout = true;
        if (_session is not null && !_session.Release()) {
            if (reason == LogoutReason.UserRequested || reason == LogoutReason.ApplicationClosing) {
                msgBox = new() {
                    Message = "Failed to save latest changes to disk. Continue logout and lose changes?",
                    Caption = "Journal Commit Failure",
                    Buttons = MessageBoxButton.YesNoCancel,
                    Image = MessageBoxImage.Warning,
                    Timeout = 10_000
                };
                _ = msgBox.ShowDialog();
                continueLogout = msgBox.Result == MessageBoxResult.Yes;
            }
            if (continueLogout) {
                _session.Release(force: true);
            }
        }
        if (continueLogout) {
            EnableRaisingEvents = false;
            _timer.Stop();
            _session?.PropertyChanged -= Session_PropertyChanged;
            _session = null;
            _activeEntry = null;
            JournalMenu.IsEnabled = false;
            LoginMenu.IsEnabled = true;
            LogoutMenu.IsEnabled = false;
            Rtf.Reset();
            Entries = ReadOnlyJournal.Empty;
            Rtf.RichText = WelcomeMessage;
            _locking = false;
            Cover.Visibility = Visibility.Hidden;
            SensitiveArea.Visibility = Visibility.Visible;
        }
        return continueLogout;
    }
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
        switch (msg) {
            case SessionChangeMessage:
                if (wParam.ToInt32() == SessionLockParam) {
                    OnTerminateSession(LogoutReason.WorkstationLocked);
                }
                break;
            case EndSessionMessage:
                if (wParam != IntPtr.Zero) {
                    OnTerminateSession(LogoutReason.OsShutdown);
                }
                break;
        }
        return IntPtr.Zero;
    }

    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSRegisterSessionNotification", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterSessionNotification(IntPtr hWnd, int dwFlags);

    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSUnRegisterSessionNotification", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterSessionNotification(IntPtr hWnd);
}