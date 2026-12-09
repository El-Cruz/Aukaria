using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Aukaria.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace Aukaria.Infrastructure.Services;

public sealed class EmailService : IEmailService
{
    private const string ResendEndpoint = "https://api.resend.com/emails";
    private const string DefaultFrom = "Aukaria Notificaciones <notificaciones@mail.aukaria.com>";

    private readonly HttpClient _httpClient;
    private readonly IConfiguration? _configuration;
    private readonly ILogger<EmailService> _logger;
    private readonly ResiliencePipeline<HttpResponseMessage> _resiliencePipeline;

    public EmailService(
        HttpClient httpClient,
        ILogger<EmailService> logger,
        IConfiguration? configuration = null)
    {
        _httpClient = httpClient;
        _logger = logger;
        _configuration = configuration;
        _resiliencePipeline = CrearPipelineResiliencia();
    }

    public async Task<bool> EnviarOtpAsync(string destinatario, string codigoOtp, CancellationToken cancellationToken = default)
    {
        string subject = "Aukaria — Código de verificación";
        string html = $@"<div style=""font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;max-width:480px;margin:0 auto;padding:24px;border:1px solid #e5e5e5;border-radius:12px;background:#ffffff;color:#111111"">
  <p style=""margin:0 0 8px;font-size:12px;font-weight:700;letter-spacing:0.15em;text-transform:uppercase;color:#666666"">AUKARIA · VERIFICACIÓN DE ACCESO</p>
  <h2 style=""margin:0 0 16px;font-size:20px;font-weight:700;color:#111111"">Tu código de verificación</h2>
  <p style=""margin:0 0 16px;font-size:14px;line-height:1.5;color:#333333"">Ingresa el siguiente código de un solo uso para iniciar sesión en Aukaria:</p>
  <div style=""margin:0 0 16px;padding:14px 20px;border-radius:8px;background:#f5f5f5;text-align:center;font-family:'Courier New',Courier,monospace;font-size:28px;font-weight:700;letter-spacing:0.25em;color:#111111"">{codigoOtp}</div>
  <p style=""margin:0 0 12px;font-size:13px;color:#555555"">Este código expira en <strong>5 minutos</strong>. Si no solicitaste este acceso, puedes ignorar este mensaje.</p>
  <hr style=""border:none;border-top:1px solid #eeeeee;margin:16px 0"" />
  <p style=""margin:0;font-size:11px;color:#888888"">Aukaria — Plataforma de Análisis Predial</p>
</div>";
        string text = $"AUKARIA - Código de verificación\n\nTu código de verificación es: {codigoOtp}\n\nEste código expira en 5 minutos. Si no solicitaste este acceso, puedes ignorar este mensaje.\n\nAukaria — Plataforma de Análisis Predial";

        return await EnviarViaResendAsync(destinatario, subject, html, text, null, null, cancellationToken);
    }

    public async Task<bool> EnviarReporteAsync(
        string destinatario,
        string nombreArchivo,
        byte[] adjunto,
        string fmi,
        CancellationToken cancellationToken = default)
    {
        string subject = $"Informe Jurídico Predial — FMI {fmi}";
        string html = $"<p>Adjunto encontrarás el informe jurídico predial correspondiente al FMI <strong>{fmi}</strong>.</p>";
        string text = $"Adjunto encontrarás el informe jurídico predial correspondiente al FMI {fmi}.";

        return await EnviarViaResendAsync(destinatario, subject, html, text, nombreArchivo, adjunto, cancellationToken);
    }

    private async Task<bool> EnviarViaResendAsync(
        string destinatario,
        string subject,
        string html,
        string? text,
        string? nombreArchivo,
        byte[]? adjunto,
        CancellationToken cancellationToken)
    {
        string apiKey = Environment.GetEnvironmentVariable("RESEND_API_KEY")
            ?? _configuration?["RESEND_API_KEY"]
            ?? _configuration?["Resend:ApiKey"]
            ?? string.Empty;

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogError("[RESEND ERROR] La variable de entorno RESEND_API_KEY no está configurada para el envío a {Destinatario}.", destinatario);
            throw new InvalidOperationException("La clave de API de Resend (RESEND_API_KEY) no está configurada en las variables de entorno.");
        }

        string replyTo = _configuration?["Email:ReplyTo"] ?? "soporte@aukaria.com";
        var payload = new Dictionary<string, object?>
        {
            ["from"] = DefaultFrom,
            ["to"] = new[] { destinatario },
            ["reply_to"] = replyTo,
            ["subject"] = subject,
            ["html"] = html
        };

        if (!string.IsNullOrWhiteSpace(text))
        {
            payload["text"] = text;
        }

        if (!string.IsNullOrWhiteSpace(nombreArchivo) && adjunto is { Length: > 0 })
        {
            payload["attachments"] = new[]
            {
                new
                {
                    filename = nombreArchivo,
                    content = Convert.ToBase64String(adjunto)
                }
            };
        }

        string json = JsonSerializer.Serialize(payload);
        string bearerToken = apiKey.Trim();

        _logger.LogInformation("[RESEND] Enviando correo a {Destinatario} con asunto '{Subject}'", destinatario, subject);

        HttpResponseMessage response;
        try
        {
            response = await _resiliencePipeline.ExecuteAsync(async token =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, ResendEndpoint)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

                return await _httpClient.SendAsync(request, token);
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("[RESEND] El envío de correo a {Destinatario} fue cancelado por el cliente.", destinatario);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[RESEND ERROR] Excepción al enviar correo a {Destinatario}: {Mensaje}", destinatario, ex.Message);
            throw;
        }

        using (response)
        {
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("[RESEND ERROR] Falló el envío de correo a {Destinatario}. Status: {StatusCode}, Detalle: {Detalle}",
                    destinatario, response.StatusCode, responseBody);
                throw new HttpRequestException($"Error de Resend API al enviar a {destinatario} [{response.StatusCode}]: {responseBody}");
            }

            string resendId = ExtraerResendId(responseBody);
            _logger.LogInformation("[RESEND SUCCESS] Correo enviado exitosamente a {Destinatario}. ResendId={ResendId}", destinatario, resendId);
            return true;
        }
    }

    private static string ExtraerResendId(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return "sin-id";
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
            {
                return idProp.GetString() ?? "sin-id";
            }
        }
        catch (JsonException)
        {
            // Ignora cuerpos no JSON
        }

        return "sin-id";
    }

    private static bool EsEstadoTransitorio(HttpStatusCode statusCode)
    {
        int code = (int)statusCode;
        return statusCode == HttpStatusCode.TooManyRequests || code >= 500;
    }

    private static ResiliencePipeline<HttpResponseMessage> CrearPipelineResiliencia()
    {
        var retryOptions = new RetryStrategyOptions<HttpResponseMessage>
        {
            ShouldHandle = args =>
            {
                if (args.Outcome.Exception is HttpRequestException)
                {
                    return ValueTask.FromResult(true);
                }
                if (args.Outcome.Exception is TaskCanceledException tce && !tce.CancellationToken.IsCancellationRequested)
                {
                    return ValueTask.FromResult(true);
                }
                if (args.Outcome.Result is HttpResponseMessage res && EsEstadoTransitorio(res.StatusCode))
                {
                    res.Dispose();
                    return ValueTask.FromResult(true);
                }
                return ValueTask.FromResult(false);
            },
            MaxRetryAttempts = 2,
            Delay = TimeSpan.FromSeconds(1),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true
        };

        return new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(retryOptions)
            .Build();
    }
}
