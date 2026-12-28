using Microsoft.Extensions.Logging.Testing;
using NetSparkleUpdater.AppCastGenerator;
using System;
using System.IO;

namespace NetSparkle.Tests.AppCastGenerator
{
    public class SignatureManagerFixture : IDisposable
    {
        public const string CollectionName = "signature-manager";

        private readonly string _temporaryDirectory;
        private readonly FakeLogger<SignatureManager> _logger;
        private readonly SignatureManager _manager;

        public SignatureManagerFixture()
        {
            _temporaryDirectory = Path.Combine(Path.GetTempPath(), $"netsparkle-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_temporaryDirectory);
            _logger = new FakeLogger<SignatureManager>();

            _manager = CreateSignatureManager("netsparkle-tests");
        }

        public SignatureManager CreateSignatureManager(string temp_directory_name)
        {
            var keysProvider = new KeysProvider(
            [
                new EnvironmentKeysProvider(),
                new ValueKeysProvider(),
                new FileKeysProvider()
            ]);
            var signatureManager = new SignatureManager(keysProvider, _logger);
            var fileKeysProvider = signatureManager.KeysProvider.GetRequiredProvider<FileKeysProvider>();
            fileKeysProvider.SetStorageDirectory(Path.Combine(_temporaryDirectory, temp_directory_name));
            signatureManager.Generate(true);
            return signatureManager;
        }

        public SignatureManager GetSignatureManager()
        {
            return _manager;
        }

        public void CleanupSignatureManager(SignatureManager manager)
        {
            var fileKeysProvider = manager.KeysProvider.GetRequiredProvider<FileKeysProvider>();
            var storageDir = fileKeysProvider.GetStorageDirectory();
            if (Directory.Exists(storageDir) && storageDir.StartsWith(_temporaryDirectory, StringComparison.Ordinal))
            {
                Directory.Delete(storageDir, true);
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing && Directory.Exists(_temporaryDirectory))
            {
                Directory.Delete(_temporaryDirectory, true);
            }
        }
    }
}