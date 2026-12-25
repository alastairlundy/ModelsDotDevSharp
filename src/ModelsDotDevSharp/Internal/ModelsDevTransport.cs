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

using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;

namespace ModelsDotDevSharp.Internal;

/// <summary>
/// Sends models.dev HTTP requests and decodes their responses with source-generated JSON metadata.
/// </summary>
/// <remarks>
/// Each call creates its own <see cref="HttpClient"/> from the supplied factory and validates
/// <see cref="ModelsDevOptions.BaseAddress"/> before sending the request.
/// </remarks>
internal static class ModelsDevTransport
{
    /// <summary>
    /// Fetches a collection endpoint and decodes its JSON array.
    /// </summary>
    /// <typeparam name="TElement">The element type of the collection to decode.</typeparam>
    /// <param name="httpClientFactory">The factory used to create the HTTP client.</param>
    /// <param name="options">The configured <see cref="ModelsDevOptions"/>.</param>
    /// <param name="relativePath">The endpoint path relative to the configured base address.</param>
    /// <param name="typeInfo">Source-generated type information for the array to decode.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The decoded array, or an empty array when the response body is empty or decodes to
    /// <see langword="null"/>.
    /// </returns>
    internal static async Task<TElement[]> GetCollectionAsync<TElement>(
        IHttpClientFactory httpClientFactory,
        IOptions<ModelsDevOptions> options,
        string relativePath,
        JsonTypeInfo<TElement[]> typeInfo,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(typeInfo);

        HttpClient client = CreateClient(httpClientFactory, options.Value);

        using HttpResponseMessage response = await client.GetAsync(relativePath, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        TElement[]? elements = await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);

        return elements ?? Array.Empty<TElement>();
    }

    /// <summary>
    /// Fetches a document endpoint and decodes its JSON body.
    /// </summary>
    /// <typeparam name="TDocument">The document type to decode.</typeparam>
    /// <param name="httpClientFactory">The factory used to create the HTTP client.</param>
    /// <param name="options">The configured <see cref="ModelsDevOptions"/>.</param>
    /// <param name="relativePath">The endpoint path relative to the configured base address.</param>
    /// <param name="typeInfo">Source-generated type information for the document to decode.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The decoded document, or <see langword="null"/> when the response body is empty or decodes to
    /// <see langword="null"/>.
    /// </returns>
    internal static async Task<TDocument?> GetDocumentAsync<TDocument>(
        IHttpClientFactory httpClientFactory,
        IOptions<ModelsDevOptions> options,
        string relativePath,
        JsonTypeInfo<TDocument> typeInfo,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(typeInfo);

        HttpClient client = CreateClient(httpClientFactory, options.Value);

        using HttpResponseMessage response = await client.GetAsync(relativePath, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates an HTTP client whose base address is the validated configured endpoint.
    /// </summary>
    /// <param name="httpClientFactory">The factory used to create the HTTP client.</param>
    /// <param name="options">The configured <see cref="ModelsDevOptions"/>.</param>
    /// <returns>The configured HTTP client.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="options"/> has no <see cref="ModelsDevOptions.BaseAddress"/>, or the address is not
    /// an absolute <c>http</c> or <c>https</c> URI.
    /// </exception>
    private static HttpClient CreateClient(IHttpClientFactory httpClientFactory, ModelsDevOptions options)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.BaseAddress))
        {
            throw new InvalidOperationException(
                "ModelsDevOptions.BaseAddress must be configured to an absolute http or https URI.");
        }

        if (!Uri.TryCreate(options.BaseAddress, UriKind.Absolute, out Uri? baseAddress)
            || (!string.Equals(baseAddress.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(baseAddress.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"ModelsDevOptions.BaseAddress '{options.BaseAddress}' must be an absolute http or https URI.");
        }

        HttpClient client = httpClientFactory.CreateClient();
        client.BaseAddress = baseAddress;
        return client;
    }
}
