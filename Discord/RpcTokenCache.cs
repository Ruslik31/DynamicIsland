using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Discord;

internal sealed class RpcTokenCache(string path)
{
    // Reset and token migration can race with the previous IPC worker.
    static readonly object Gate = new();

    internal string? Load(CancellationToken ct)
    {
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(path)) return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("protectedToken", out var encrypted))
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted.GetBytesFromBase64(),
                        null, DataProtectionScope.CurrentUser));
                if (doc.RootElement.TryGetProperty("token", out var legacy) &&
                    legacy.GetString() is { Length: > 0 } token)
                {
                    if (!Save(token, ct)) File.Delete(path);
                    return token;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException
                or JsonException or FormatException or InvalidOperationException) { }
            return null;
        }
    }

    internal bool Save(string token, CancellationToken ct)
    {
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(token),
                    null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(
                    new { protectedToken = encrypted, savedAt = DateTime.UtcNow }));
                File.Move(temp, path, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                return false;
            }
            finally
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal bool Clear()
    {
        lock (Gate)
        {
            try { File.Delete(path); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }
}
