using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Documents;

namespace SapphTools.Journaling; 
public class JournalEntry : INotifyPropertyChanged {
    private readonly bool SupressChangedEvent = true;
    public int? Id { get; set; }
    public DateTime Created { get; set; }
    public DateTime Modified { get; set; }
    public string Content {
        get;
        set {
            if (field != value) {
                field = value;
                Modified = DateTime.Now;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Modified));
            }
        }
    } = string.Empty;
    public string Title {
        get {
            FlowDocument doc = new();
            TextRange range = new(doc.ContentStart, doc.ContentEnd);
            using MemoryStream ms = new(Encoding.UTF8.GetBytes(Content));
            range.Load(ms, DataFormats.Rtf);
            string[] lines = range.Text.Split(
                Environment.NewLine, 
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
            );
            if (lines.Length == 0) {
                return string.Empty;
            }
            int len = Math.Min(lines[0].Length, 50);
            return lines[0][..len];
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public JournalEntry(DateTime created, DateTime modified, string content, int? id = null) {
        Id = id;
        Created = created;
        Content = content;
        Modified = modified;
        SupressChangedEvent = false;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) {
        if (!SupressChangedEvent) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
