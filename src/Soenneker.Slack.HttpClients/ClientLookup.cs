using System;

namespace Soenneker.Slack.HttpClients;

// Publish the lookup atomically without extending the lifetime of the original credential.
internal sealed record ClientLookup(string BaseUrl, Uri BaseUri, string Id);
