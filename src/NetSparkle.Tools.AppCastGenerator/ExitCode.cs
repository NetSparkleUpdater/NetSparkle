namespace NetSparkleUpdater.Tools.AppCastGenerator
{
    /// <summary>
    /// Exit codes returned by the app cast generator process.
    /// Each failure has its own value so CI scripts can tell
    /// different errors apart instead of guessing from console output.
    /// </summary>
    internal enum ExitCode
    {
        Success = 0,
        ErrorInvalidArguments = 1,
        ErrorCouldNotLoadPrivateKey = 2,
        ErrorCouldNotLoadPublicKey = 3,
        ErrorKeyGenerationFailed = 4,
        ErrorCouldNotGenerateSignature = 5,
        ErrorSignatureInvalid = 6,
        ErrorNoOutputDirectory = 7,
        ErrorCouldNotLoadAppCastItems = 8,
    }
}
