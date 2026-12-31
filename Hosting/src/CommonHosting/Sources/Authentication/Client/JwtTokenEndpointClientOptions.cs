using System;

namespace Mis.CommonHosting.Authentication.Client;

public sealed class JwtTokenEndpointClientOptions
{
    public Uri TokenEndpoint { get; init; } = null!;
    public TimeSpan RefreshSkew { get; init; } = TimeSpan.FromSeconds(30);
}
