using Microsoft.Data.Sqlite;
using SapphTools.Credential;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace SapphTools.Journaling;

internal class Session : INotifyPropertyChanged {
    public SecureCred? Credential {
        get;
        private set {
            if (ReferenceEquals(field, value)) {
                return;
            }
            field?.Dispose();
            field = value;
        }
    }
    public FileInfo? JournalPath { get; private set; }
    public SqliteConnection? Connection { get; private set; }
    public Journal? Journal { get; private set; }
    public Exception? LastException {
        get;
        set {
            if (field != value) {
                field = value;
                OnPropertyChanged();
            }
        }
    }

    [MemberNotNullWhen(true, nameof(Credential), nameof(JournalPath), nameof(Connection))]
    public bool IsValid => Credential is not null && Credential.IsValid &&
        JournalPath is not null && 
        Connection is not null && Connection.State == ConnectionState.Open;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Session(Window owner) {
        Credential = new(new WindowInteropHelper(owner).Handle, "Enter your Journaling login");
        if (!Credential.IsValid) {
            Credential?.Dispose();
            Credential = null;
            throw new CredentialException("Could not create a valid Credential object.", CredentialExceptionReason.Unknown);
        }
        if (Credential.GetUserName(false) is not string username) {
            Credential?.Dispose();
            Credential = null;
            throw new CredentialException("You must enter a user name!", CredentialExceptionReason.NoUsername);
        }
        byte[] userBytes = Encoding.UTF8.GetBytes(username);
        // Persistent journal filename derivation constant
        // NEVER regenerate or modify this value
        // Changing it breaks discovery of existing journals
        byte[] glutamate = [138, 81, 101, 245, 33, 163, 6, 126, 92, 68, 216, 149, 106, 180, 177, 121, 203, 84,
            36, 67, 91, 58, 198, 234, 44, 202, 169, 189, 71, 222, 114, 33, 77, 202, 216, 186, 101, 77, 101,
            207, 178, 38, 146, 226, 101, 17, 201, 19, 182, 198, 17, 241, 128, 147, 158, 47, 141, 43, 41, 54,
            69, 229, 179, 141, 113, 59, 248, 50, 130, 136, 135, 181, 135, 185, 55, 204, 147, 236, 110, 197,
            236, 199, 160, 180, 223, 196, 14, 214, 75, 30, 77, 29, 196, 233, 156, 80, 201, 162, 26, 192, 107,
            124, 22, 52, 121, 23, 156, 224, 82, 226, 195, 164, 66, 245, 173, 202, 147, 86, 41, 169, 89, 133,
            24, 81, 68, 45, 230, 146];
        Span<byte> hashBytes = new byte[userBytes.Length + glutamate.Length];
        userBytes.CopyTo(hashBytes);
        glutamate.CopyTo(hashBytes[userBytes.Length..]);
        Span<byte> hash = SHA256.HashData(hashBytes);
        string hashString = Convert.ToHexStringLower(hash);
        JournalPath = new(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"{hashString}.esj")
        );
        if (!JournalPath.Exists) {
            MessageBoxResult resp = MessageBox.Show(
                "No journal exists associated with that credential. Create a new one?",
                "Existing journal not found",
                MessageBoxButton.YesNo
            );
            if (resp != MessageBoxResult.Yes) {
                JournalPath = null;
                Credential.Dispose();
                Credential = null;
                LastException = new OperationCanceledException("Journal creation was denied.");
                return;
            }
            Journal = [];
            Journal.PropertyChanged += Journal_PropertyChanged;
            Journal.CollectionChanged += Journal_CollectionChanged;
            ConfirmSchema();
            return;
        }
        byte[] rawData = [];
        Span<byte> clearBytes = [];
        try {
            try {
                rawData = File.ReadAllBytes(JournalPath.FullName);
            } catch {
                throw;
            }
            try {
                clearBytes = Credential.Decrypt(rawData);
            } catch {
                throw new CredentialException("Failed to decrypt and deserialize database", CredentialExceptionReason.BadPassword);
            }
            try {
                OpenConnection();
            } catch {
                throw;
            }
            try {
                SqliteApi.Deserialize(Connection, clearBytes);
            } catch {
                throw new CredentialException("Failed to decrypt and deserialize database", CredentialExceptionReason.BadPassword);
            }
            try {
                LoadJournalFromDb();
            } catch {
                throw;
            }
        } catch {
            JournalPath = null;
            Credential.Dispose();
            Credential = null;
            throw;
        } finally {
            CryptographicOperations.ZeroMemory(clearBytes);
            CryptographicOperations.ZeroMemory(rawData);
        }
    }

    [MemberNotNull(nameof(Credential), nameof(JournalPath), nameof(Connection))]
    public void Commit() {
        if (!IsValid) {
            throw new InvalidOperationException("Cannot commit a journal with an invalid session");
        }
        Span<byte> dbData = SqliteApi.Serialize(Connection);
        Span<byte> encryptedImage = Credential.Encrypt(dbData, true);
        string tempPath = $"{JournalPath.FullName}.{Guid.NewGuid():N}.tmp";
        try {
            using FileStream fs = File.Open(tempPath, FileMode.Create);
            fs.Write(encryptedImage);
            fs.Flush(flushToDisk: true);
            fs.Close();
            File.Move(tempPath, JournalPath.FullName, overwrite: true);
        } catch {
            try {
                File.Delete(tempPath);
            } catch (Exception ex) {
                Debug.WriteLine(ex);
            }
            throw;
        }
    }
    public bool Release(bool force = false) {
        bool success = true;
        try {
            Commit();
        } catch (Exception ex) {
            success = false;
            if (!force) {
                LastException = ex;
                return false;
            }
        }
        Credential?.Dispose();
        Credential = null;
        JournalPath = null;
        if (Journal is not null) {
            Journal.PropertyChanged -= Journal_PropertyChanged;
            Journal.CollectionChanged -= Journal_CollectionChanged;
            Journal = null;
        }
        Connection?.Dispose();
        Connection = null;
        return success;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) {
        if (propertyName == nameof(LastException) && LastException is not null) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    #region Private Methods
    #region Database Instantiation Workflow
    [MemberNotNull(nameof(Connection))]
    private bool InstantiateConnection() {
        if (Connection is null) {
            Connection = new("Data Source=:memory:");
            Connection.Open();
            return true;
        }
        return false;
    }
    [MemberNotNull(nameof(Connection))]
    private void OpenConnection() {
        if (Connection?.State == ConnectionState.Open) {
            return;
        }
        if (InstantiateConnection()) {
            return;
        }
        Connection.Open();
    }
    [MemberNotNull(nameof(Connection))]
    private void ConfirmSchema() {
        OpenConnection();
        using SqliteCommand cmd = new() {
            CommandText = """
                CREATE TABLE IF NOT EXISTS journal (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    created_date TEXT NOT NULL UNIQUE,
                    modified_date TEXT NOT NULL,
                    entry_text TEXT NOT NULL
                );
""",
            Connection = Connection
        };
        cmd.ExecuteNonQuery();
    }
    [MemberNotNull(nameof(Connection), nameof(Journal))]
    private void LoadJournalFromDb() {
        ConfirmSchema();
        using SqliteCommand cmd = new() {
            CommandText = "SELECT * FROM journal",
            Connection = Connection
        };
        SqliteDataReader reader = cmd.ExecuteReader();
        List<JournalEntry> entries = [];
        while (reader.Read()) {
            JournalEntry entry = new(
                DateTime.Parse(reader.GetString("created_date")),
                DateTime.Parse(reader.GetString("modified_date")),
                reader.GetString("entry_text"),
                reader.GetInt32("id")
            );
            entries.Add(entry);
        }
        Journal = [.. entries];
        Journal.PropertyChanged += Journal_PropertyChanged;
        Journal.CollectionChanged += Journal_CollectionChanged;
    }
    #endregion Database Instantiation Workflow
    private void DeleteEntry(JournalEntry entry) {
        if (Journal is null || !entry.Id.HasValue) {
            return;
        }
        using SqliteCommand cmd = new() {
            CommandText = "DELETE FROM journal WHERE id=@id;",
            Connection = Connection
        };
        SqliteParameter id = new("@id", SqliteType.Integer) {
            Value = entry.Id
        };
        cmd.Parameters.Add(id);
        cmd.ExecuteScalar();
        try {
            Commit();
        } catch (Exception ex) {
            LastException = ex;
        }
    }
    private void InsertEntry(JournalEntry entry) {
        if (Journal is null) {
            return;
        }
        using SqliteCommand cmd = new() {
            CommandText = "INSERT INTO journal (id, created_date, modified_date, entry_text) " +
                "VALUES (@id, @created, @modified, @entryText) " +
                "RETURNING id;",
            Connection = Connection
        };
        SqliteParameter id = new("@id", SqliteType.Integer) {
            Value = entry.Id.HasValue ? entry.Id : DBNull.Value
        };
        SqliteParameter created = new("@created", SqliteType.Text) {
            Value = entry.Created
        };
        SqliteParameter modified = new("@modified", SqliteType.Text) {
            Value = entry.Modified
        };
        SqliteParameter entryText = new("@entryText", SqliteType.Text) {
            Value = entry.Content
        };
        try {
            cmd.Parameters.AddRange([id, created, modified, entryText]);
            entry.Id = Convert.ToInt32(cmd.ExecuteScalar());
            Commit();
        } catch (Exception ex) {
            LastException = ex;
        }
    }
    private void Journal_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) {
        switch (e.Action) {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
                foreach (JournalEntry entry in e.NewItems?.OfType<JournalEntry>() ?? []) {
                    InsertEntry(entry);
                }
                break;
            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
                foreach (JournalEntry entry in e.OldItems?.OfType<JournalEntry>() ?? []) {
                    DeleteEntry(entry);
                }
                break;
            default:
                return;
        }
    }
    private void Journal_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) {
        ConfirmSchema();
        if (Journal is null) {
            throw new UnreachableException();
        }
        if (sender is not JournalEntry entry) {
            return;
        }
        if (e.PropertyName == "Content") {
            UpdateEntry(entry);
        }
    }
    private void UpdateEntry(JournalEntry entry) {
        if (Journal is null) {
            return;
        }
        if (!entry.Id.HasValue) {
            InsertEntry(entry);
            return;
        }
        using SqliteCommand cmd = new() {
            CommandText = "UPDATE journal " +
                "SET modified_date=@modified, entry_text=@entryText " +
                "WHERE id=@id;",
            Connection = Connection
        };
        SqliteParameter id = new("@id", SqliteType.Integer) {
            Value = entry.Id
        };
        SqliteParameter modified = new("@modified", SqliteType.Text) {
            Value = entry.Modified
        };
        SqliteParameter entryText = new("@entryText", SqliteType.Text) {
            Value = entry.Content
        };
        try {
            cmd.Parameters.AddRange([id, modified, entryText]);
            cmd.ExecuteScalar();
            Commit();
        } catch (Exception ex) {
            LastException = ex;
        }
    }
    #endregion Private Methods
}