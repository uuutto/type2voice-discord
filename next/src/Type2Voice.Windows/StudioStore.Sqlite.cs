using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Type2Voice.Windows;

public sealed partial class StudioStore
{
    // All callers hold the store lock. SQL text is fixed and user data is always bound.
    private sealed class Database : SafeHandleZeroOrMinusOneIsInvalid
    {
        private const string Library = "winsqlite3.dll";
        private const int Row = 100, Done = 101;

        public Database(string path) : base(ownsHandle: true)
        {
            var result = sqlite3_open16(path, out var connection);
            SetHandle(connection);
            try
            {
                Check(result);
                Query("PRAGMA busy_timeout=3000");
                Query("PRAGMA secure_delete=ON");
                Query("CREATE TABLE IF NOT EXISTS state (id INTEGER PRIMARY KEY CHECK (id=1), json TEXT NOT NULL)");
                Query("CREATE TABLE IF NOT EXISTS clips (id TEXT PRIMARY KEY, bytes INTEGER NOT NULL)");
            }
            catch { Dispose(); throw; }
        }

        public List<string> Query(string sql, params string[] args)
        {
            ObjectDisposedException.ThrowIf(IsClosed, this);
            Check(sqlite3_prepare16_v2(handle, sql, -1, out var statement, 0));
            try
            {
                // SQLITE_TRANSIENT copies the UTF-16 text before the marshalled strings are released.
                for (var i = 0; i < args.Length; i++)
                    Check(sqlite3_bind_text16(statement, i + 1, args[i], -1, -1));
                var rows = new List<string>();
                int result;
                while ((result = sqlite3_step(statement)) == Row)
                    rows.Add(Marshal.PtrToStringUni(sqlite3_column_text16(statement, 0))
                        ?? throw new InvalidDataException("无法读取本地数据。"));
                if (result != Done) Check(result);
                return rows;
            }
            finally
            {
                sqlite3_finalize(statement);
                GC.KeepAlive(this);
            }
        }

        public void Transaction(Action action)
        {
            Query("BEGIN IMMEDIATE");
            try
            {
                action();
                Query("COMMIT");
            }
            catch
            {
                Query("ROLLBACK");
                throw;
            }
        }

        private void Check(int result)
        {
            if (result == 0) return;
            var reason = IsInvalid ? null : Marshal.PtrToStringUni(sqlite3_errmsg16(handle));
            throw new IOException($"本地数据库操作失败 ({result})。{reason}");
        }

        protected override bool ReleaseHandle() => sqlite3_close_v2(handle) == 0;

        [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_open16(string path, out nint db);
        [DllImport(Library)] private static extern int sqlite3_close_v2(nint db);
        [DllImport(Library)] private static extern nint sqlite3_errmsg16(nint db);
        [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_prepare16_v2(nint db, string sql, int size, out nint statement, nint tail);
        [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_bind_text16(nint statement, int index, string value, int size, nint destructor);
        [DllImport(Library)] private static extern int sqlite3_step(nint statement);
        [DllImport(Library)] private static extern nint sqlite3_column_text16(nint statement, int column);
        [DllImport(Library)] private static extern int sqlite3_finalize(nint statement);
    }
}
