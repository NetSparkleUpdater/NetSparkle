using Chaos.NaCl;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Security.Cryptography;

namespace NetSparkleUpdater.AppCastGenerator
{
    public class SignatureManager
    {
        public KeysProvider KeysProvider { get; }

        private readonly ILogger _logger;

        public SignatureManager(KeysProvider keysProvider, ILogger<SignatureManager> logger)
        {
            KeysProvider = keysProvider;
            _logger = logger;
        }

        public bool Generate(bool force = false)
        {
            if (KeysProvider.KeysExist() && !force)
            {
                _logger.LogError("Keys already exist, use --force to force regeneration");

                return false;
            }

            // start key generation
            _logger.LogInformation("Generating key pair...");

            var (privateKey, publicKey) = GenerateKeys();

            var publicKeyBase64 = Convert.ToBase64String(publicKey);
            var privateKeyBase64 = Convert.ToBase64String(privateKey);

            FileKeysProvider fileKeysProvider = KeysProvider.GetRequiredProvider<FileKeysProvider>();

            fileKeysProvider.SetPrivateKey(privateKeyBase64);
            fileKeysProvider.SetPublicKey(publicKeyBase64);

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Storing public/private keys to {StoragePath}", fileKeysProvider.GetStorageDirectory());
            }

            return true;
        }

        internal static (byte[] PrivateKey, byte[] PublicKey) GenerateKeys()
        {
            var seed = RandomNumberGenerator.GetBytes(32);
            //Ed25519.KeyPairFromSeed(out byte[] publicKey, out byte[] privateKey, seed);
            var publicKey = Ed25519.PublicKeyFromSeed(seed);

            return (seed, publicKey);
        }

        public bool VerifySignature(Stream stream, string signature)
        {
            if (!KeysProvider.KeysExist())
            {
                _logger.LogError("Keys do not exist");

                return false;
            }

            // code for reading stream in chunks modified from https://stackoverflow.com/a/7542077/3938401
            const int chunkSize = 1024 * 1024 * 25;
            var validator = new Ed25519Signer();
            validator.InitWithNonExpandedPrivateKey(KeysProvider.GetPublicKey(), KeysProvider.GetPrivateKey());
            // read file in chunks
            byte[] buffer = new byte[chunkSize]; // read in chunks of 25 MB
            int bytesRead;
            while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                validator.AddToBuffer(buffer, 0, bytesRead);
            }
            return validator.VerifySignature(Convert.FromBase64String(signature));
        }

        public string? GetSignatureForFile(Stream stream)
        {
            if (!KeysProvider.KeysExist())
            {
                _logger.LogError("Keys do not exist");

                return null;
            }

            var validator = new Ed25519Signer();
            validator.InitWithNonExpandedPrivateKey(KeysProvider.GetPublicKey(), KeysProvider.GetPrivateKey());
            // read file in chunks
            const int chunkSize = 1024 * 1024 * 25;
            byte[] buffer = new byte[chunkSize]; // read in chunks of 25 MB
            int bytesRead;
            while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                validator.AddToBuffer(buffer, 0, bytesRead);
            }
            return Convert.ToBase64String(validator.GenerateSignature());
        }

        internal string GetSignatureForData(byte[] data)
        {
            var signer = new Ed25519Signer();
            signer.InitWithNonExpandedPrivateKey(KeysProvider.GetPublicKey(), KeysProvider.GetPrivateKey());
            signer.AddToBuffer(data, 0, data.Length);
            return Convert.ToBase64String(signer.GenerateSignature());
        }
    }
}
