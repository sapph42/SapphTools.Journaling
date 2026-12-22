using Microsoft.Data.Sqlite;
using SQLitePCL;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace SapphTools.Journaling;

internal static partial class SqliteApi {
    private const string NativeLibrary = "e_sqlite3";
    private const string MainSchema = "main";
    private const int SqliteOk = 0;
    private const uint DeserializeFreeOnClose = 0x01;
    private const uint DeserializeResizable = 0x02;

    public static unsafe Span<byte> Serialize(SqliteConnection connection) {
        sqlite3 handle = GetOpenHandle(connection);
        IntPtr image = NativeSerialize(handle, MainSchema, out long size, 0);
        if (image == IntPtr.Zero) {
            throw new InvalidOperationException("SQLite could not serialize the database. Initialize a new journal's schema before saving it.");
        }
        try {
            if (size <= 0 || size > Array.MaxLength) {
                throw new InvalidOperationException($"SQLite returned an unsupported database image size: {size} bytes");
            }
            Span<byte> nativeImage = new(image.ToPointer(), (int)size);
            try {
                return nativeImage.ToArray();
            } finally {
                CryptographicOperations.ZeroMemory(nativeImage);
            }
        } finally {
            NativeFree(image);
        }
    }
    public static unsafe void Deserialize(SqliteConnection connection, ReadOnlySpan<byte> image) {
        sqlite3 handle = GetOpenHandle(connection);
        if (image.IsEmpty) {
            throw new ArgumentException("The SQLite database image is empty.", nameof(image));
        }
        long size = image.Length;
        IntPtr buffer = NativeMalloc64((ulong)size);
        if (buffer == IntPtr.Zero) {
            throw new OutOfMemoryException($"SQLite could not allocate {size} bytes for the database image.");
        }
        int result;
        bool nativeCallReturned = false;
        try {
            image.CopyTo(new Span<byte>(buffer.ToPointer(), image.Length));
            result = NativeDeserialize(handle, MainSchema, buffer, size, size, DeserializeFreeOnClose | DeserializeResizable);
            nativeCallReturned = true;
        } finally {
            if (!nativeCallReturned) {
                CryptographicOperations.ZeroMemory(new Span<byte>(buffer.ToPointer(), image.Length));
                NativeFree(buffer);
            }
        }
        if (result != SqliteOk) {
            throw new SqliteException($"SQLite could not deserialize the datebase image (result code {result}.", result);
        }
    }
    private static sqlite3 GetOpenHandle(SqliteConnection connection) {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != System.Data.ConnectionState.Open || connection.Handle is not sqlite3 handle) {
            throw new InvalidOperationException("Open the SQLite connection first.");
        }
        return handle;
    }

    [LibraryImport(NativeLibrary, EntryPoint = "sqlite3_serialize", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static partial IntPtr NativeSerialize(sqlite3 database, string schema, out long size, uint flags);

    [LibraryImport(NativeLibrary, EntryPoint = "sqlite3_deserialize", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static partial int NativeDeserialize(sqlite3 database, string schema, IntPtr image, long imageSize, long bufferSize, uint flags);

    [LibraryImport(NativeLibrary, EntryPoint = "sqlite3_malloc64", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static partial IntPtr NativeMalloc64(ulong size);

    [LibraryImport(NativeLibrary, EntryPoint = "sqlite3_free", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static partial void NativeFree(IntPtr buffer);
}