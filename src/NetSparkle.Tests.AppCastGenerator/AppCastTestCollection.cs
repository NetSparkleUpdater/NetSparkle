using Xunit;

namespace NetSparkle.Tests.AppCastGenerator
{
    [CollectionDefinition(SignatureManagerFixture.CollectionName, DisableParallelization = true)]
    public class SignatureManagerCollection : ICollectionFixture<SignatureManagerFixture>
    {

    }
}
