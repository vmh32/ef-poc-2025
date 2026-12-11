using EdiConsole.Validation;
using EdiConsole.Validation.Envelope;
using EdiConsole.Validation.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace EdiConsole.Tests.Validation;

/// <summary>What <see cref="ValidationServiceExtensions.AddValidation"/> registers resolves, rules and all.</summary>
public sealed class ValidationServiceExtensionsTests
{
    [Fact]
    public void The_validators_resolve_with_every_dependency_registered()
    {
        var services = new ServiceCollection();
        services.AddLogging();                                                       // the host adds this in the app
        services.AddValidation();

        // ValidateOnBuild fails here, not at the first file, if a dependency is missing.
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.IsType<TransactionValidator>(provider.GetRequiredService<ITransactionValidator>());
        Assert.IsType<EnvelopeValidator>(provider.GetRequiredService<IEnvelopeValidator>());
    }
}
