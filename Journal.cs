using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace SapphTools.Journaling;

public class ReadOnlyJournal : ReadOnlyObservableCollection<JournalEntry> {
    public new static readonly ReadOnlyJournal Empty = new([]);
    internal ReadOnlyJournal(ObservableCollection<JournalEntry> list) : base(list) { }
}

[CollectionBuilder(typeof(JournalBuilder), nameof(JournalBuilder.Create))]
public class Journal : IEnumerable<JournalEntry>, INotifyPropertyChanged {
    private readonly ObservableCollection<JournalEntry> _entries = [];

    public JournalEntry this[int index] => _entries[index];

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<NotifyCollectionChangedEventArgs>? CollectionChanged;
    

    [SetsRequiredMembers]
    public Journal() {
        _entries.CollectionChanged += OnJournalCollectionChanged;
    }
    public Journal(IEnumerable<JournalEntry> entries) : base() {
        foreach (JournalEntry entry in entries) {
            entry.PropertyChanged += OnJournalEntryPropertyChanged;
            _entries.Add(entry);
        }
        _entries.CollectionChanged += OnJournalCollectionChanged;

    }
    internal Journal(ReadOnlySpan<JournalEntry> items) : base() {
        foreach (JournalEntry entry in items) {
            entry.PropertyChanged += OnJournalEntryPropertyChanged;
            _entries.Add(entry);
        }
        _entries.CollectionChanged += OnJournalCollectionChanged;
    }

    public void Add(JournalEntry entry) {
        entry.PropertyChanged += OnJournalEntryPropertyChanged;
        _entries.Add(entry);
    }
    public IEnumerator<JournalEntry> GetEnumerator() {
        return ((IEnumerable<JournalEntry>)_entries).GetEnumerator();
    }
    public bool Remove(JournalEntry entry) {
        if (_entries.Remove(entry)) {
            entry.PropertyChanged -= OnJournalEntryPropertyChanged;
            return true;
        }
        return false;
    }
    public ReadOnlyJournal ToReadOnlyJournal() {
        return new(_entries);
    }
    public void Update(JournalEntry entry) {

        if (_entries.FirstOrDefault(e => ReferenceEquals(e, entry)) is JournalEntry foundEntry) {
            foundEntry.Content = entry.Content;
        } else {
            Add(entry);
        }
    }

    private void OnJournalCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) {
        CollectionChanged?.Invoke(this, e);
    }
    private void OnJournalEntryPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        PropertyChanged?.Invoke(sender, e);
    }
    IEnumerator IEnumerable.GetEnumerator() {
        return ((IEnumerable)_entries).GetEnumerator();
    }
}
public static class JournalBuilder {
    public static Journal Create(ReadOnlySpan<JournalEntry> items) => new(items);
}