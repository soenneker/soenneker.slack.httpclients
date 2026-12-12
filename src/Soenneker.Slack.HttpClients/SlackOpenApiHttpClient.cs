using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Hashing.XxHash;
using Soenneker.Slack.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Slack.HttpClients;

/// <inheritdoc cref="ISlackOpenApiHttpClient" />
public sealed class SlackOpenApiHttpClient : ISlackOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _configuration;
    private readonly string _baseUrl;
    private readonly string _authHeaderName;
    private readonly string _authHeaderValueTemplate;
    private volatile ClientLookup? _lastLookup;
    private readonly ConcurrentDictionary<string, byte> _clientIds = new();
    private readonly string _instanceId = Guid.NewGuid().ToString("N");

    private const string _prodBaseUrl = "https://slack.com";

    public SlackOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _configuration = config;
        _baseUrl = config["Slack:ClientBaseUrl"] ?? _prodBaseUrl;
        _authHeaderName = config["Slack:AuthHeaderName"] ?? "Authorization";
        _authHeaderValueTemplate = config["Slack:AuthHeaderValueTemplate"] ?? "Bearer {token}";
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return Get(_configuration.GetStringStrict("Slack:ApiKey"), _baseUrl, cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        return Get(apiKey, _baseUrl, cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, string baseUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        ClientLookup? lookup = _lastLookup;
        if (lookup is null || !string.Equals(lookup.BaseUrl, baseUrl, StringComparison.Ordinal) ||
            !lookup.Key.TryGetTarget(out string? previous) || !ReferenceEquals(previous, apiKey))
        {
            var baseUri = new Uri(baseUrl, UriKind.Absolute);
            string id = GetClientId(apiKey, baseUri);
            _clientIds.TryAdd(id, 0);
            _lastLookup = lookup = new ClientLookup(new WeakReference<string>(apiKey), baseUrl, baseUri, id);
        }

        return _httpClientCache.Get(lookup.Id,
            (apiKey, baseUri: lookup.BaseUri, authHeaderName: _authHeaderName, authHeaderValueTemplate: _authHeaderValueTemplate), static state =>
            {
                string authHeaderValue = state.authHeaderValueTemplate.Replace("{token}", state.apiKey, StringComparison.Ordinal);

                return new HttpClientOptions
                {
                    BaseAddress = state.baseUri,
                    DefaultRequestHeaders = new Dictionary<string, string>
                    {
                        {state.authHeaderName, authHeaderValue},
                    }
                };
            }, cancellationToken);
    }

    private string GetClientId(string apiKey, Uri baseUri)
    {
        string value = string.Concat(apiKey, "\0", baseUri, "\0", _authHeaderName, "\0", _authHeaderValueTemplate);

        return $"{nameof(SlackOpenApiHttpClient)}:{_instanceId}:{XxHash3Util.Hash(value)}";
    }

    public void Dispose()
    {
        foreach (string clientId in _clientIds.Keys)
        {
            _httpClientCache.RemoveSync(clientId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (string clientId in _clientIds.Keys)
        {
            await _httpClientCache.Remove(clientId);
        }
    }
}
