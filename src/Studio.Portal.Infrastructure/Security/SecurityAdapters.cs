using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;

namespace Studio.Portal.Infrastructure.Security;

public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    public string Protect(string purpose, string plaintext) => provider.CreateProtector(purpose).Protect(plaintext);
    public string Unprotect(string purpose, string protectedValue) => provider.CreateProtector(purpose).Unprotect(protectedValue);
}

public sealed class EmailOptions
{
    /// <summary>Pickup (desarrollo: escribe archivos .eml) o Smtp.</summary>
    public string Mode { get; set; } = "Pickup";
    public string PickupDirectory { get; set; } = ".portal-data/mail";
    public string From { get; set; } = "no-reply@studio-portal.local";
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool SmtpSsl { get; set; } = true;
    public string? SmtpUser { get; set; }
    public string? SmtpPassword { get; set; }
}

/// <summary>Correo de desarrollo: escribe cada mensaje como archivo. Nunca registra el cuerpo en los logs.</summary>
public sealed class PickupEmailSender(IOptions<EmailOptions> options, ILogger<PickupEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var directory = Path.GetFullPath(options.Value.PickupDirectory);
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.eml");
        await File.WriteAllTextAsync(file, $"From: {options.Value.From}\nTo: {message.To}\nSubject: {message.Subject}\nContent-Type: text/plain; charset=utf-8\n\n{message.Body}\n", cancellationToken);
        logger.LogInformation("Correo de desarrollo escrito en la carpeta de recogida.");
    }
}

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var o = options.Value;
        using var client = new SmtpClient(o.SmtpHost ?? throw new InvalidOperationException("Falta Portal:Email:SmtpHost."), o.SmtpPort) { EnableSsl = o.SmtpSsl };
        if (!string.IsNullOrEmpty(o.SmtpUser)) client.Credentials = new NetworkCredential(o.SmtpUser, o.SmtpPassword);
        using var mail = new MailMessage(o.From, message.To, message.Subject, message.Body);
        await client.SendMailAsync(mail, cancellationToken);
    }
}

/// <summary>
/// Prueba de conectividad de destinos registrados: sin redirecciones, 5 s de espera y bloqueo de direcciones
/// privadas o de bucle local salvo en desarrollo (protección SSRF).
/// </summary>
public sealed class HttpDestinationProbe(IHttpClientFactory factory) : IDestinationProbe
{
    public const string ClientName = "destination-probe";

    public async Task<ProbeResult> ProbeAsync(Uri url, CancellationToken cancellationToken)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await factory.CreateClient(ClientName).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return new ProbeResult(response.IsSuccessStatusCode, (int)response.StatusCode, response.IsSuccessStatusCode ? "Disponible" : "Responde con error", watch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or BlockedAddressException)
        {
            return new ProbeResult(false, null, ex is BlockedAddressException ? "Dirección no permitida" : "No disponible", watch.ElapsedMilliseconds);
        }
    }

    public static SocketsHttpHandler CreateHandler(bool allowLoopback) => new()
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = async (context, cancellationToken) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            var allowed = addresses.Where(a => allowLoopback ? !IsPrivate(a) || IPAddress.IsLoopback(a) : !IsPrivate(a)).ToArray();
            if (allowed.Length == 0) throw new BlockedAddressException();
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };

    public static bool IsPrivate(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.Equals(IPAddress.IPv6Any);
        var b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
               || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || b[0] >= 224;
    }
}

public sealed class BlockedAddressException() : HttpRequestException("Dirección de destino no permitida.");
