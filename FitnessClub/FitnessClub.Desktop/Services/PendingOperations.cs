using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FitnessClub.Desktop.Services;

internal sealed class PendingOperations(ApiClient api)
{
    private string Key(string operation)
    {
        var data = Encoding.UTF8.GetBytes($"{api.Staff?.DatabaseId}|{api.Staff?.Id}|{operation}");
        return Convert.ToHexString(SHA256.HashData(data));
    }

    private static T WithFile<T>(string key, Func<string, T> action)
    {
        using var mutex = new Mutex(false, "FitnessClub.Pending." + key);
        try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FitnessClub", "pending");
            Directory.CreateDirectory(dir);
            return action(Path.Combine(dir, key));
        }
        finally { mutex.ReleaseMutex(); }
    }

    public Guid Get(string operation) => WithFile(Key(operation), path =>
    {
        if (File.Exists(path)) return Guid.Parse(File.ReadAllText(path));
        var request = Guid.NewGuid();
        var temp = path + "." + request.ToString("N");
        File.WriteAllText(temp, request.ToString());
        File.Move(temp, path);
        return request;
    });

    public void Complete(string operation, Guid request) => WithFile(Key(operation), path =>
    {
        if (File.Exists(path) && File.ReadAllText(path) == request.ToString()) File.Delete(path);
        return true;
    });
}
