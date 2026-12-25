/*
    MIT License

    Copyright (c) 2026 Alastair Lundy

    Permission is hereby granted, free of charge, to any person obtaining a copy
    of this software and associated documentation files (the "Software"), to deal
    in the Software without restriction, including without limitation the rights
    to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
    copies of the Software, and to permit persons to whom the Software is
    furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all
    copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
    IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
    FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
    AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
    LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
    OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
    SOFTWARE.
 */

using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelsDotDevSharp.Abstractions;
using ModelsDotDevSharp.Contexts;
using ModelsDotDevSharp.Extensions;
using ModelsDotDevSharp.Internal;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Covers repository endpoint paths, collection and document response policies, and transport
/// base-address validation against canned HTTP responses.
/// </summary>
public class TransportPolicyTests
{
    private const string NullDecodeBody = "null";
    private const string EmptyCollectionBody = "{}";
    private const string PopulatedProvidersBody = """{"openai":{"name":"OpenAI"}}""";
    private const string PopulatedProvidersWithModelsBody =
        """{"openai":{"name":"OpenAI","models":{"gpt-1":{"name":"GPT One"}}}}""";
    private const string PopulatedModelsBody = """{"oai/gpt-1":{"name":"GPT One"}}""";
    private const string UnifiedNullBodyMessage =
        "The models.dev API response body was empty or deserialized to null.";
    private const string MissingBaseAddressMessage =
        "ModelsDevOptions.BaseAddress must be configured to an absolute http or https URI.";

    [Test]
    public async Task CollectionRepositories_YieldEmpty_WhenResponseDecodesToNull()
    {
        CannedHttpMessageHandler handler = new(NullDecodeBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();
        IModelMetadataRepository modelMetadata = provider.GetRequiredService<IModelMetadataRepository>();

        AIProviderInfo[] providers = await modelInfo.GetProviderInfosAsync().ConfigureAwait(true);
        AIModelMetadata[] models = await modelMetadata.EnumerateModelMetadataAsync().ToArrayAsync().ConfigureAwait(true);

        await Assert.That(providers).IsEmpty();
        await Assert.That(models).IsEmpty();

        await Assert.That(handler.RequestedPaths.Length).IsEqualTo(2);
        await Assert.That(handler.RequestedPaths[0]).IsEqualTo("/api.json");
        await Assert.That(handler.RequestedPaths[1]).IsEqualTo("/models.json");
    }

    [Test]
    public async Task CollectionRepositories_YieldEmpty_WhenResponseDecodesToEmptyCollection()
    {
        CannedHttpMessageHandler handler = new(EmptyCollectionBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();
        IModelMetadataRepository modelMetadata = provider.GetRequiredService<IModelMetadataRepository>();

        AIProviderInfo[] providers = await modelInfo.GetProviderInfosAsync().ConfigureAwait(true);
        IAsyncEnumerable<AIModelMetadata> models = modelMetadata.EnumerateModelMetadataAsync();

        await Assert.That(providers).IsEmpty();
        await Assert.That(models).IsEmpty();
    }

    [Test]
    public async Task ModelInfoRepository_ReturnsProviders_AndRequestsApiJson()
    {
        CannedHttpMessageHandler handler = new(PopulatedProvidersBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();

        AIProviderInfo[] providers = await modelInfo.GetProviderInfosAsync().ConfigureAwait(true);

        await Assert.That(providers.Length).IsEqualTo(1);
        await Assert.That(providers[0].Id).IsEqualTo("openai");
        await Assert.That(handler.RequestedPaths.Length).IsEqualTo(1);
        await Assert.That(handler.RequestedPaths[0]).IsEqualTo("/api.json");
    }

    [Test]
    public async Task Transport_MapsNullDecodeBody_ToEmptyArray()
    {
        CannedHttpMessageHandler handler = new(NullDecodeBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();

        AIProviderInfo[] providers = await modelInfo.GetProviderInfosAsync().ConfigureAwait(true);

        await Assert.That(providers).IsEmpty();
        await Assert.That(handler.RequestedPaths.Length).IsEqualTo(1);
        await Assert.That(handler.RequestedPaths[0]).IsEqualTo("/api.json");
    }

    [Test]
    public async Task CatalogRepository_ThrowsInvalidDataException_OnNullBody_AndRequestsCatalogJson()
    {
        CannedHttpMessageHandler handler = new(NullDecodeBody);
        using ServiceProvider provider = BuildProvider(handler);

        ICatalogRepository catalog = provider.GetRequiredService<ICatalogRepository>();

        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.GetCatalogAsync())
            .WithMessage(UnifiedNullBodyMessage, StringComparison.OrdinalIgnoreCase);

        await Assert.That(handler.RequestedPaths.Length).IsEqualTo(1);
        await Assert.That(handler.RequestedPaths[0]).IsEqualTo("/catalog.json");
    }

    [Test]
    public async Task Transport_AcceptsHttpAndHttpsBaseAddresses()
    {
        CannedHttpMessageHandler handler = new(PopulatedProvidersBody);
        IHttpClientFactory factory = new CannedHttpClientFactory(handler);
        string[] baseAddresses = ["https://models.dev/", "http://localhost:8080", "HTTPS://models.dev/"];

        foreach (string baseAddress in baseAddresses)
        {
            IOptions<ModelsDevOptions> options = Options.Create(
                new ModelsDevOptions { BaseAddress = baseAddress });

            AIProviderInfo[] providers = await ModelsDevTransport.GetCollectionAsync(
                factory,
                options,
                "/api.json",
                ModelInfoJsonContext.Default.AIProviderInfoArray).ConfigureAwait(true);

            await Assert.That(providers.Length).IsEqualTo(1);
            await Assert.That(providers[0].Id).IsEqualTo("openai");
        }
    }

    [Test]
    public async Task Transport_RejectsBlankAndInvalidBaseAddresses()
    {
        IHttpClientFactory factory = new CannedHttpClientFactory(new CannedHttpMessageHandler(PopulatedProvidersBody));
        IOptions<ModelsDevOptions> blankOptions = Options.Create(
            new ModelsDevOptions { BaseAddress = "   " });

        await Assert.ThrowsAsync<InvalidOperationException>(() => ModelsDevTransport.GetCollectionAsync(
                factory,
                blankOptions,
                "/api.json",
                ModelInfoJsonContext.Default.AIProviderInfoArray))
            .WithMessage(MissingBaseAddressMessage, StringComparison.Ordinal);

        string[] invalidAddresses = ["relative/path", "file:///tmp/models.json"];
        foreach (string baseAddress in invalidAddresses)
        {
            IOptions<ModelsDevOptions> options = Options.Create(
                new ModelsDevOptions { BaseAddress = baseAddress });

            await Assert.ThrowsAsync<InvalidOperationException>(() => ModelsDevTransport.GetCollectionAsync(
                    factory,
                    options,
                    "/api.json",
                    ModelInfoJsonContext.Default.AIProviderInfoArray))
                .WithMessage(
                    $"ModelsDevOptions.BaseAddress '{baseAddress}' must be an absolute http or https URI.",
                    StringComparison.Ordinal);
        }
    }

    [Test]
    public async Task TransportFetchMethods_RejectNullArguments()
    {
        IHttpClientFactory factory = new CannedHttpClientFactory(new CannedHttpMessageHandler(EmptyCollectionBody));
        IOptions<ModelsDevOptions> options = Options.Create(new ModelsDevOptions());

        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetCollectionAsync<AIProviderInfo>(
            null!, options, "/api.json", ModelInfoJsonContext.Default.AIProviderInfoArray));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetCollectionAsync<AIProviderInfo>(
            factory, null!, "/api.json", ModelInfoJsonContext.Default.AIProviderInfoArray));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetCollectionAsync<AIProviderInfo>(
            factory, options, null!, ModelInfoJsonContext.Default.AIProviderInfoArray));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetCollectionAsync<AIProviderInfo>(
            factory, options, "/api.json", null!));

        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetDocumentAsync<AICatalog>(
            null!, options, "/catalog.json", CatalogJsonContext.Default.AICatalog));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetDocumentAsync<AICatalog>(
            factory, null!, "/catalog.json", CatalogJsonContext.Default.AICatalog));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetDocumentAsync<AICatalog>(
            factory, options, null!, CatalogJsonContext.Default.AICatalog));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ModelsDevTransport.GetDocumentAsync<AICatalog>(
            factory, options, "/catalog.json", null!));
    }

    [Test]
    public async Task GetProviderInfoById_ReturnsMatchingProvider_WhenFound()
    {
        CannedHttpMessageHandler handler = new(PopulatedProvidersBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();

        AIProviderInfo providerInfo = await modelInfo.GetProviderInfoByIdAsync("openai").ConfigureAwait(true);

        await Assert.That(providerInfo.Id).IsEqualTo("openai");
    }

    [Test]
    public async Task GetProviderInfoById_ThrowsArgumentException_WhenNotFound()
    {
        CannedHttpMessageHandler handler = new(PopulatedProvidersBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();

        await Assert.ThrowsAsync<ArgumentException>(() => modelInfo.GetProviderInfoByIdAsync("anthropic"));
    }

    [Test]
    public async Task GetModelInfoById_ReturnsMatchingModel_WhenFound()
    {
        CannedHttpMessageHandler handler = new(PopulatedProvidersWithModelsBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();

        AIModelInfo model = await modelInfo.GetModelInfoByIdAsync("openai", "gpt-1").ConfigureAwait(true);

        await Assert.That(model.Id).IsEqualTo("gpt-1");
    }

    [Test]
    public async Task GetModelInfoById_ThrowsArgumentException_WhenNotFound()
    {
        CannedHttpMessageHandler handler = new(PopulatedProvidersWithModelsBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelInfoRepository modelInfo = provider.GetRequiredService<IModelInfoRepository>();

        await Assert.ThrowsAsync<ArgumentException>(() => modelInfo.GetModelInfoByIdAsync("openai", "gpt-2"));
    }

    [Test]
    public async Task GetModelMetadata_ReturnsMatchingMetadata_WhenFound()
    {
        CannedHttpMessageHandler handler = new(PopulatedModelsBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelMetadataRepository modelMetadata = provider.GetRequiredService<IModelMetadataRepository>();

        AIModelMetadata metadata = await modelMetadata.GetModelMetadataAsync("oai/gpt-1").ConfigureAwait(true);

        await Assert.That(metadata.Id).IsEqualTo("oai/gpt-1");
    }

    [Test]
    public async Task GetModelMetadata_ThrowsArgumentException_WhenNotFound()
    {
        CannedHttpMessageHandler handler = new(PopulatedModelsBody);
        using ServiceProvider provider = BuildProvider(handler);

        IModelMetadataRepository modelMetadata = provider.GetRequiredService<IModelMetadataRepository>();

        await Assert.ThrowsAsync<ArgumentException>(() => modelMetadata.GetModelMetadataAsync("oai/gpt-2"));
    }

    private static ServiceProvider BuildProvider(CannedHttpMessageHandler handler)
    {
        ServiceCollection services = new();
        services.AddModelsDotDevSharp();
        services.AddSingleton<IHttpClientFactory>(new CannedHttpClientFactory(handler));
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Creates HTTP clients that send requests through a canned message handler.
    /// </summary>
    private sealed class CannedHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>
    /// Records each requested path and returns a canned JSON response.
    /// </summary>
    private sealed class CannedHttpMessageHandler(string body) : HttpMessageHandler
    {
        private readonly List<string> _requestedPaths = [];

        public string[] RequestedPaths => [.. _requestedPaths];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _requestedPaths.Add(request.RequestUri?.AbsolutePath ?? string.Empty);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            });
        }
    }
}
