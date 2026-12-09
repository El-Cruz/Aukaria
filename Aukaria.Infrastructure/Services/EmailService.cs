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
        string html = $"<p>Tu código de verificación de Aukaria es: <strong>{codigoOtp}</strong></p><p>Este código expira en 5 minutos.</p>";

        return await EnviarViaResendAsync(destinatario, subject, html, null, null, cancellationToken);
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

        return await EnviarViaResendAsync(destinatario, subject, html, nombreArchivo, adjunto, cancellationToken);
    }

    private async Task<bool> EnviarViaResendAsync(
        string destinatario,
        string subject,
        string html,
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

        var payload = new Dictionary<string, object?>
        {
            ["from"] = DefaultFrom,
            ["to"] = new[] { destinatario },
            ["subject"] = subject,
            ["html"] = html
        };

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
            if (!response.IsSuccessStatusCode)
            {
                string errorDetalle = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError("[RESEND ERROR] Falló el envío de correo a {Destinatario}. Status: {StatusCode}, Detalle: {Detalle}",
                    destinatario, response.StatusCode, errorDetalle);
                throw new HttpRequestException($"Error de Resend API al enviar a {destinatario} [{response.StatusCode}]: {errorDetalle}");
            }

            _logger.LogInformation("[RESEND SUCCESS] Correo enviado exitosamente a {Destinatario}.", destinatario);
            return true;
        }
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
