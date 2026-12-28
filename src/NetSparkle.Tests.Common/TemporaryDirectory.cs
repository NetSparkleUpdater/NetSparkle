using System;
using System.IO;

namespace NetSparkle.Tests.Common
{
    public static class TemporaryDirectory
    {
        public static string Create()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"netsparkle-unit-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            return tempDir;
        }

        public static void Delete(string path)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
    }
}
