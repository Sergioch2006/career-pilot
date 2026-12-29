using System.Net;
using System.Net.Sockets;

namespace CareerPilot.Api.Helpers;

/// <summary>
/// Proteção contra SSRF para as ferramentas de pesquisa acionadas pelo LLM a
/// partir de texto não confiável (descrição da vaga). Só URLs http/https
/// públicas são permitidas: loopback, rede local, link-local, endereços
/// reservados/documentação e hostnames internos são bloqueados, inclusive
/// após resolução DNS e em redirecionamentos (via ConnectCallback).
/// </summary>
public static class PublicUrlGuard
{
    private static readonly string[] BlockedHostSuffixes =
    [
        ".localhost",
        ".local",
        ".internal",
        ".home",
        ".lan",
        ".corp"
    ];

    /// <summary>
    /// Handler HTTP que só conecta em endereços públicos. Usar no cliente
    /// nomeado de pesquisa para fechar também DNS rebinding e redirect para
    /// rede interna: a conexão é feita no IP validado, mantendo Host/SNI.
    /// </summary>
    public static SocketsHttpHandler CreateHttpHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5,
        ConnectCallback = ConnectToPublicAddressAsync
    };

    /// <summary>
    /// Valida uma URL antes da requisição. Retorna a mensagem de recusa ou
    /// null quando a URL é pública e pode ser acessada.
    /// </summary>
    public static async Task<string?> ValidatePublicHttpUrlAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        const string blocked = "URL bloqueada por segurança: apenas endereços públicos http/https são permitidos.";

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return blocked;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || IsBlockedHostName(uri.Host))
        {
            return blocked;
        }

        if (IPAddress.TryParse(uri.Host, out var literalAddress))
        {
            return IsPublicAddress(literalAddress) ? null : blocked;
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.Host, cancellationToken);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return blocked;
        }

        return addresses.Length > 0 && addresses.All(IsPublicAddress) ? null : blocked;
    }

    public static bool IsBlockedHostName(string host)
    {
        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();

        if (normalized.Length == 0 || normalized == "localhost")
        {
            return true;
        }

        if (IPAddress.TryParse(normalized, out var address))
        {
            return !IsPublicAddress(address);
        }

        // Hostname de um rótulo só (ex.: "servidor") é nome de rede interna.
        if (!normalized.Contains('.'))
        {
            return true;
        }

        return BlockedHostSuffixes.Any(suffix => normalized.EndsWith(suffix, StringComparison.Ordinal));
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsPublicIPv4(bytes),
            AddressFamily.InterNetworkV6 => IsPublicIPv6(bytes),
            _ => false
        };
    }

    private static bool IsPublicIPv4(byte[] b)
    {
        // 0.0.0.0/8, 10.0.0.0/8, 127.0.0.0/8
        if (b[0] is 0 or 10 or 127)
        {
            return false;
        }

        // 100.64.0.0/10 (CGNAT), 169.254.0.0/16 (link-local)
        if ((b[0] == 100 && b[1] is >= 64 and <= 127) || (b[0] == 169 && b[1] == 254))
        {
            return false;
        }

        // 172.16.0.0/12, 192.168.0.0/16 (rede privada)
        if ((b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168))
        {
            return false;
        }

        // 192.0.0.0/24, 192.0.2.0/24, 192.88.99.0/24, 198.51.100.0/24,
        // 203.0.113.0/24 (reservados/documentação), 198.18.0.0/15 (benchmark)
        if ((b[0] == 192 && b[1] == 0 && b[2] is 0 or 2) ||
            (b[0] == 192 && b[1] == 88 && b[2] == 99) ||
            (b[0] == 198 && b[1] == 51 && b[2] == 100) ||
            (b[0] == 203 && b[1] == 0 && b[2] == 113) ||
            (b[0] == 198 && b[1] is 18 or 19))
        {
            return false;
        }

        // 224.0.0.0/4 (multicast) e 240.0.0.0/4 (reservado, inclui broadcast)
        return b[0] < 224;
    }

    private static bool IsPublicIPv6(byte[] b)
    {
        // ::/128 e ::1/128 já tratados; fe80::/10 link-local, fec0::/10
        // site-local (deprecado), fc00::/7 unique-local, ff00::/8 multicast
        if ((b[0] == 0xFE && (b[1] & 0xC0) == 0x80) ||
            (b[0] == 0xFE && (b[1] & 0xC0) == 0xC0) ||
            (b[0] & 0xFE) == 0xFC ||
            b[0] == 0xFF)
        {
            return false;
        }

        // 100::/64 discard, 2001:db8::/32 documentação, 2001:2::/48 benchmark
        if ((b[0] == 0x01 && b[1] == 0x00 && b[2] == 0 && b[3] == 0) ||
            (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) ||
            (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x02))
        {
            return false;
        }

        // Túneis/tradução que embutem IPv4 (Teredo 2001::/32, 6to4 2002::/16,
        // NAT64 64:ff9b::/96): o destino real poderia ser privado.
        if ((b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0) ||
            (b[0] == 0x20 && b[1] == 0x02) ||
            (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B))
        {
            return false;
        }

        return true;
    }

    private static async ValueTask<Stream> ConnectToPublicAddressAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;

        if (IsBlockedHostName(host))
        {
            throw new HttpRequestException($"Conexão bloqueada por segurança: host não público '{host}'.");
        }

        var addresses = IPAddress.TryParse(host, out var literalAddress)
            ? [literalAddress]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);

        var publicAddresses = addresses.Where(IsPublicAddress).ToArray();
        if (publicAddresses.Length == 0)
        {
            throw new HttpRequestException($"Conexão bloqueada por segurança: '{host}' não resolve para endereço público.");
        }

        Exception? lastError = null;
        foreach (var address in publicAddresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };

            try
            {
                await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                lastError = ex;
                socket.Dispose();

                if (ex is OperationCanceledException)
                {
                    throw;
                }
            }
        }

        throw new HttpRequestException($"Falha ao conectar em '{host}'.", lastError);
    }
}
