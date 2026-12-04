using CommandLine;
using Microsoft.Extensions.Logging;
using NetSparkleUpdater.Tools.AppCastGenerator;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NetSparkleUpdater.AppCastGenerator
{
    internal class Program
    {
        private class MicrosoftLoggingHelpWriter : TextWriter
        {
            public override Encoding Encoding => Encoding.UTF8;

            private readonly ILogger _logger;

            public MicrosoftLoggingHelpWriter(ILogger logger)
            {
                _logger = logger;
            }

            public override void Write(string? value)
            {
                base.Write(value);

                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("{Value}", value);
                }
            }
        }

        static int Main(string[] args)
        {
            var loggerFactory = LoggerFactory.Create(builder =>
            {
                builder.AddConsole();
            });

            var logger = loggerFactory.CreateLogger<Program>();

            var keysProvider = new KeysProvider(
            [
                new EnvironmentKeysProvider(),
                new ValueKeysProvider(),
                new FileKeysProvider()
            ]);

            var signatureManager = new SignatureManager(keysProvider, loggerFactory.CreateLogger<SignatureManager>());

            return Run(args, loggerFactory, signatureManager);
        }

        internal static int Run(string[] args, ILoggerFactory loggerFactory, SignatureManager signatureManager)
        {
            // By default, if no args given, print help
            if (args.Length == 0)
            {
                args = ["--help"];
            }

            Parser parser = new(settings => settings.HelpWriter = new MicrosoftLoggingHelpWriter(loggerFactory.CreateLogger<Program>()));

            return (int)parser.ParseArguments<Options>(args)
                .MapResult(
                    opts => Run(opts, loggerFactory, signatureManager),
                    errs => HandleParseError(errs));
        }

        private static ExitCode Run(Options opts, ILoggerFactory loggerFactory, SignatureManager signatureManager)
        {
            ILogger<Program> logger = loggerFactory.CreateLogger<Program>();

            if (opts.ShowExtendedExamples)
            {
                PrintExtendedExamples(logger);

                return ExitCode.Success;
            }

            if (!string.IsNullOrWhiteSpace(opts.PathToKeyFiles))
            {
                var fileKeysProvider = signatureManager.KeysProvider.GetRequiredProvider<FileKeysProvider>();
                fileKeysProvider.SetStorageDirectory(opts.PathToKeyFiles);
            }

            if (opts.ExportKeys)
            {
                var privateKey = signatureManager.KeysProvider.GetPrivateKey();
                var publicKey = signatureManager.KeysProvider.GetPublicKey();

                if (privateKey == null && publicKey == null)
                {
                    logger.LogError("You must first generate keys before trying to export them!");

                    return ExitCode.ErrorKeysDoNotExist;
                }

                if (privateKey == null)
                {
                    logger.LogError("Could not load private key!");

                    return ExitCode.ErrorCouldNotLoadPrivateKey;
                }

                if (publicKey == null)
                {
                    logger.LogError("Could not load public key!");

                    return ExitCode.ErrorCouldNotLoadPublicKey;
                }

                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Private Key:");
                    logger.LogInformation("{PrivateKey}", Convert.ToBase64String(privateKey));
                    logger.LogInformation("Public Key:");
                    logger.LogInformation("{PublicKey}", Convert.ToBase64String(publicKey));
                }

                return ExitCode.Success;
            }

            if (opts.GenerateKeys)
            {
                var didSucceed = signatureManager.Generate(opts.ForceRegeneration);

                if (didSucceed)
                {
                    logger.LogInformation("Keys successfully generated");

                    return ExitCode.Success;
                }

                logger.LogError("Keys failed to generate");

                return ExitCode.ErrorKeyGenerationFailed;
            }

            if (!string.IsNullOrWhiteSpace(opts.PublicKeyOverride))
            {
                var valueKeysProvider = signatureManager.KeysProvider.GetRequiredProvider<ValueKeysProvider>();
                valueKeysProvider.SetPublicKey(opts.PublicKeyOverride);
            }

            if (!string.IsNullOrWhiteSpace(opts.PrivateKeyOverride))
            {
                var valueKeysProvider = signatureManager.KeysProvider.GetRequiredProvider<ValueKeysProvider>();
                valueKeysProvider.SetPrivateKey(opts.PrivateKeyOverride);
            }

            if (opts.BinaryToSign != null)
            {
                if (File.Exists(opts.BinaryToSign))
                {
                    using var binaryToSignStream = File.OpenRead(opts.BinaryToSign);

                    var signature = signatureManager.GetSignatureForFile(binaryToSignStream);

                    if (signature == null)
                    {
                        logger.LogError("Could not generate signature for binary!");

                        return ExitCode.ErrorCouldNotGenerateSignature;
                    }

                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation("Signature: {Signature}", signature);
                    }

                    return ExitCode.Success;
                }
                else
                {
                    logger.LogError("File not found: {BinaryToSign}", opts.BinaryToSign);

                    return ExitCode.ErrorCouldNotGenerateSignature;
                }
            }

            if (opts.BinaryToVerify != null)
            {
                using var binaryToVerifyStream = File.OpenRead(opts.BinaryToVerify);

                if (!string.IsNullOrEmpty(opts.Signature))
                {
                    var result = signatureManager.VerifySignature(binaryToVerifyStream, opts.Signature);

                    if (result)
                    {
                        logger.LogInformation($"Signature valid");

                        return ExitCode.Success;
                    }
                }

                logger.LogError($"Signature invalid");

                return ExitCode.ErrorSignatureInvalid;
            }

            // actually create the app cast
            AppCastMaker generator = opts.OutputType?.ToLowerInvariant() != "json"
                ? new XMLAppCastMaker(loggerFactory.CreateLogger<XMLAppCastMaker>(), signatureManager, opts)
                : new JsonAppCastMaker(loggerFactory.CreateLogger<JsonAppCastMaker>(), signatureManager, opts);
            var appCastFileName = generator.GetPathToAppCastOutput(
                opts.OutputDirectory ?? ".",
                opts.SourceBinaryDirectory ?? ".",
                opts.OutputFileName ?? "appcast"
            );
            var outputDirName = Path.GetDirectoryName(appCastFileName);

            if (outputDirName == null || string.IsNullOrWhiteSpace(outputDirName))
            {
                logger.LogError("Output directory name is null/whitespace");

                return ExitCode.ErrorNoOutputDirectory;
            }

            if (!Directory.Exists(outputDirName))
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Creating {OutputDirName}", outputDirName);
                }

                Directory.CreateDirectory(outputDirName);
            }

            (List<AppCastItem>? Items, string? ProductName) = generator.LoadAppCastItemsAndProductName(
                opts.SourceBinaryDirectory ?? ".",
                opts.ReparseExistingAppCast,
                () => File.OpenRead(appCastFileName),
                opts.FileToAddToAppCast ?? string.Empty);

            if (Items != null)
            {
                using var appCastWriteStream = File.OpenWrite(appCastFileName);

                generator.SerializeItems(Items, ProductName ?? string.Empty, appCastWriteStream);
                generator.CreateSignatureFile(appCastFileName, opts.SignatureFileExtension ?? string.Empty);

                return ExitCode.Success;
            }

            logger.LogError("Could not load app cast items");

            return ExitCode.ErrorCouldNotLoadAppCastItems;
        }

        static ExitCode HandleParseError(IEnumerable<Error> errs)
        {
            errs.Output();

            // --help and --version are not errors
            return errs.All(e => e is HelpRequestedError or VersionRequestedError) ? ExitCode.Success : ExitCode.ErrorInvalidArguments;
        }

        static void PrintExtendedExamples(ILogger logger)
        {
            var examples = @"
#### Key Generation
# Generate Ed25519 keys for the first time
netsparkle-generate-appcast --generate-keys
# Store keys in a custom location (use the same --key-path param when creating an app cast if storing in a custom location!)
netsparkle-generate-appcast --generate-keys --key-path path/to/store/keys
# Pass in public key via command line
netsparkle-generate-appcast --public-key-override [YourPublicKeyHere]
# Pass in private key via command line
netsparkle-generate-appcast --private-key-override [YourPrivateKeyHere]

# By default, your Ed25519 signatures are stored on disk in your local 
# application data folder in a subdirectory called `netsparkle`. 
# If you want to export your keys to the console, you can do:
netsparkle-generate-appcast --export

# You can also store your keys in the following environment variables:
# set public key: SPARKLE_PUBLIC_KEY
# set private key: SPARKLE_PRIVATE_KEY

#### Generate a signature for a binary without creating an app cast:
netsparkle-generate-appcast --generate-signature path/to/binary.exe

#### Verifying Binaries
netsparkle-generate-appcast --verify path/to/binary.exe --signature base_64_signature

#### Using a custom key location:
# If your keys are sitting on disk somewhere
# (`NetSparkle_Ed25519.priv` and `NetSparkle_Ed25519.pub` -- both 
# in base 64 and both on disk in the same folder!), you can pass in 
# the path to these keys like this:
netsparkle-generate-appcast --key-path path/to/keys/

#### Generating an app cast

# Generate an app cast for Windows executables that are sitting in a 
# specific directory
netsparkle-generate-appcast -a directory/for/appcast/output/ -e exe -b directory/with/binaries/ -o windows

# Add change log info to your app cast
netsparkle-generate-appcast -b binary/folder -p change/log/folder

# Customize download URL for binaries and change logs
netsparkle-generate-appcast -b binary/folder -p change/log/folder -u https://example.com/downloads -l https://example.com/downloads/changelogs

# Set your application name for the app cast
netsparkle-generate-appcast -n ""My Awesome App"" -b binary/folder

# Use file versions in file names, e.g. for apps like ""My App 1.2.1.dmg""
netsparkle-generate-appcast -n ""macOS version"" -o macos -f true -b binary_folder -e dmg

# Don't overwrite the entire app cast file
netsparkle-generate-appcast --reparse-existing

# Don't overwrite the entire app cast file, but do overwrite items that are still on disk
netsparkle-generate-appcast --reparse-existing --overwrite-old-items

# Don't overwrite the entire app cast file and manually set the file version for one binary (if multiple binaries are found without corresponding version numbers, this will result in an error; you can use --file-extract-version instead and make sure your file/folder names contain version numbers)
netsparkle-generate-appcast --reparse-existing --file-version 1.2.1

";

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("{Examples}", examples);
            }
        }
    }
}
