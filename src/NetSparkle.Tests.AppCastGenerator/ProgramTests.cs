using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NetSparkle.Tests.Common;
using NetSparkleUpdater.AppCastGenerator;
using NetSparkleUpdater.Tools.AppCastGenerator;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace NetSparkle.Tests.AppCastGenerator
{
    [Collection(SignatureManagerFixture.CollectionName)]
    public class ProgramTests : IDisposable
    {
        private readonly FakeLogCollector _fakeLogCollector;
        private readonly ILoggerFactory _loggerFactory;
        private readonly SignatureManager _signatureManager;
        private readonly string _temporaryDirectory;

        public ProgramTests()
        {
            _fakeLogCollector = new FakeLogCollector();

            _loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(new FakeLoggerProvider(_fakeLogCollector)));

            _temporaryDirectory = TemporaryDirectory.Create();

            var fileKeysProvider = new FileKeysProvider();
            fileKeysProvider.SetStorageDirectory(_temporaryDirectory);

            var keysProvider = new KeysProvider(
            [
                new EnvironmentKeysProvider(),
                new ValueKeysProvider(),
                fileKeysProvider
            ]);

            _signatureManager = new SignatureManager(keysProvider, _loggerFactory.CreateLogger<SignatureManager>());
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                TemporaryDirectory.Delete(_temporaryDirectory);
            }
        }

        private string TestBinaryPath => Path.Combine(_temporaryDirectory, "test.exe");

        [Fact]
        public void ShowHelp()
        {
            string[] args = [];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Contains("-a, --appcast-output-directory        Directory to write appcast.xml")));
        }

        [Fact]
        public void ShowExamples()
        {
            string[] args =
            [
                "--show-examples"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Contains("#### Key Generation")));
        }

        [Fact]
        public void GenerateKeys_ForTheFirstTime_CreatesTheKeys()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            string[] args =
            [
                "--generate-keys"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            Assert.True(File.Exists(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName)));
            Assert.True(File.Exists(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName)));

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Equal(3, snapshot.Count);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Generating key pair...")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals($"Storing public/private keys to {defaultStorageDirectory}")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Keys successfully generated")));
        }

        [Fact]
        public void GenerateKeys_WhenTheyAlreadyExistAndForceIsNotSpecified_FailsAndDoesntTouchTheKeys()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            string[] args =
            [
                "--generate-keys"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            byte[] newPrivateKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName));
            byte[] newPublicKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName));

            _fakeLogCollector.Clear();

            result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorKeyGenerationFailed, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Equal(2, snapshot.Count);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Keys already exist, use --force to force regeneration")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Keys failed to generate")));

            byte[] existingPrivateKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName));
            byte[] existingPublicKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName));

            Assert.Equal(newPrivateKey, existingPrivateKey);
            Assert.Equal(newPublicKey, existingPublicKey);
        }

        [Fact]
        public void GenerateKeys_WhenTheyAlreadyExistWithForce_RegeneratesTheKeys()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            string[] args =
            [
                "--generate-keys"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            byte[] newPrivateKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName));
            byte[] newPublicKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName));

            _fakeLogCollector.Clear();

            args =
            [
                "--generate-keys",
                "--force"
            ];

            result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Equal(3, snapshot.Count);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Generating key pair...")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals($"Storing public/private keys to {defaultStorageDirectory}")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Keys successfully generated")));

            byte[] existingPrivateKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName));
            byte[] existingPublicKey = File.ReadAllBytes(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName));

            Assert.NotEqual(newPrivateKey, existingPrivateKey);
            Assert.NotEqual(newPublicKey, existingPublicKey);
        }

        [Fact]
        public void ExportKeys_WithNoPrivateKey_ReturnsPrivateKeyError()
        {
            File.WriteAllText(Path.Combine(_temporaryDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(new byte[] { 1, 2, 3 }));

            string[] args =
            [
                "--export"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorCouldNotLoadPrivateKey, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Could not load private key!")));
        }

        [Fact]
        public void ExportKeys_WithNoKeys_ReturnsKeyGenerationError()
        {
            string[] args =
            [
                "--export"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorKeysDoNotExist, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("You must first generate keys before trying to export them!")));
        }

        [Fact]
        public void ExportKeys_WithNoPublicKey_ReturnsPublicKeyError()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(new byte[] { 1, 2, 3 }));

            string[] args =
            [
                "--export"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorCouldNotLoadPublicKey, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Could not load public key!")));
        }

        [Fact]
        public void ExportKeys_WithPrivateAndPublicKey_ExportsKeys()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5 }));
            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(new byte[] { 6, 7, 8, 9, 10 }));

            string[] args =
            [
                "--export"
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Equal(4, snapshot.Count);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Private Key:")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("AQIDBAU=")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Public Key:")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("BgcICQo=")));
        }

        [Fact]
        public void GetSignatureForFile_WithNoKeys_ReturnsError()
        {
            File.WriteAllText(TestBinaryPath, string.Empty);

            string[] args =
            [
                "--generate-signature",
                TestBinaryPath
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorCouldNotGenerateSignature, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Equal(2, snapshot.Count);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Keys do not exist")));
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Could not generate signature for binary!")));
        }

        [Fact]
        public void GetSignatureForFile_WithInvalidFile_ReturnsError()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            var (privateKey, publicKey) = SignatureManager.GenerateKeys();

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(privateKey));
            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(publicKey));

            string[] args =
            [
                "--generate-signature",
                TestBinaryPath
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorCouldNotGenerateSignature, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals($"File not found: {TestBinaryPath}")));
        }

        [Fact]
        public void GetSignatureForFile_WithKeys_ReturnsSignature()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            var (privateKey, publicKey) = SignatureManager.GenerateKeys();

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(privateKey));
            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(publicKey));

            File.WriteAllText(TestBinaryPath, string.Empty);

            string[] args =
            [
                "--generate-signature",
                TestBinaryPath
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.StartsWith($"Signature:")));
        }

        [Fact]
        public void VerifySignature_WithNoKeys_ReturnsError()
        {
            File.WriteAllText(TestBinaryPath, string.Empty);

            string[] args =
            [
                "--verify",
                TestBinaryPath
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorSignatureInvalid, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Signature invalid")));
        }

        [Fact]
        public void VerifySignature_WithNoSignature_ReturnsError()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            var (privateKey, publicKey) = SignatureManager.GenerateKeys();

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(privateKey));
            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(publicKey));

            File.WriteAllText(TestBinaryPath, string.Empty);

            string[] args =
            [
                "--verify",
                TestBinaryPath
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.ErrorSignatureInvalid, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Error && m.Message.Equals("Signature invalid")));
        }

        [Fact]
        public void VerifySignature_WithSignature_VerifiesSuccessfully()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            var (privateKey, publicKey) = SignatureManager.GenerateKeys();

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(privateKey));
            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(publicKey));

            File.WriteAllText(TestBinaryPath, string.Empty);

            using var stream = File.OpenRead(TestBinaryPath);

            string signature = _signatureManager.GetSignatureForFile(stream);

            string[] args =
            [
                "--verify",
                TestBinaryPath,
                "--signature",
                signature
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();

            Assert.Single(snapshot);
            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals("Signature valid")));
        }

        [Fact]
        public void GenerateAppCast_CreatesSuccessfully()
        {
            string defaultStorageDirectory = _temporaryDirectory;

            var (privateKey, publicKey) = SignatureManager.GenerateKeys();

            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PrivateKeyFileName), Convert.ToBase64String(privateKey));
            File.WriteAllText(Path.Combine(defaultStorageDirectory, FileKeysProvider.PublicKeyFileName), Convert.ToBase64String(publicKey));

            File.WriteAllText(TestBinaryPath, string.Empty);

            string[] args =
            [
                "--binaries",
                _temporaryDirectory,
                "--appcast-output-directory",
                _temporaryDirectory
            ];

            int result = Program.Run(args, _loggerFactory, _signatureManager);

            Assert.Equal((int)ExitCode.Success, result);

            var snapshot = _fakeLogCollector.GetSnapshot();
            string expectedSignaturePath = Path.Combine(_temporaryDirectory, "appcast.xml.signature");

            Assert.NotNull(snapshot.FirstOrDefault(m => m.Level == LogLevel.Information && m.Message.Equals($"Wrote {expectedSignaturePath}")));
        }
    }
}
