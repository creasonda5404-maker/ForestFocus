using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>Crash-safe JSON persistence: write temp file, flush to disk, atomically replace, keep one backup.</summary>
    public static class JsonStore
    {
        public static T Load<T>(string path) where T : class
        {
            T v = TryRead<T>(path);
            if (v != null) return v;
            return TryRead<T>(path + ".bak");
        }

        private static T TryRead<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0) return null;
                var ser = new DataContractJsonSerializer(typeof(T), Settings());
                using (var ms = new MemoryStream(bytes)) return (T)ser.ReadObject(ms);
            }
            catch
            {
                return null;
            }
        }

        private static DataContractJsonSerializerSettings Settings()
        {
            return new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true };
        }

        public static void Save<T>(string path, T value)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            byte[] bytes;
            var ser = new DataContractJsonSerializer(typeof(T), Settings());
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true, "  "))
                {
                    ser.WriteObject(w, value);
                    w.Flush();
                }
                bytes = ms.ToArray();
            }
            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, path + ".bak", true);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                File.Copy(path, path + ".bak", true);
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            else
            {
                File.Move(tmp, path);
            }
        }
    }
}
