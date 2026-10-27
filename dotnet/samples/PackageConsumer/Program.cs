using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Client;

var services = new ServiceCollection();
services.AddSingleton<ISurveyAccessTokenProvider, HostTokenProvider>();
services.AddSurveyClient(new Uri("https://survey.example.com/"));
using var provider = services.BuildServiceProvider();
_ = provider.GetRequiredService<SurveyClient>();
Console.WriteLine("Client package resolved without a project reference or database dependency.");

sealed class HostTokenProvider : ISurveyAccessTokenProvider
{
    // A real host obtains a delegated user token or a management token from its identity provider.
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("Configure your identity provider before making API requests.");
}
