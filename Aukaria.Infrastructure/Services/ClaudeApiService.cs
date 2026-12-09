using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aukaria.Application.DTOs;
using Aukaria.Application.DTOs.JsonSchema;
using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Enums;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace Aukaria.Infrastructure.Services;

public sealed class ClaudeApiService : IClaudeApiService
{
    private const string Endpoint = "https://api.anthropic.com/v1/messages";
    private const string AnthropicVersion = "2023-06-01";
    private const string ModeloPorDefecto = "claude-sonnet-5-5";
    private const string ModeloRapidoPorDefecto = "claude-haiku-5-5";
    private const int MaxTokensDefault = 20000;
    private const int MaxTokensMap = 8192;
    private const int ConcurrenciaMap = 3;
    private const int MaxProgresoEstimado = 75;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ClaudeApiService> _logger;
    private readonly ResiliencePipeline<HttpResponseMessage> _resiliencePipeline;

    public ClaudeApiService(HttpClient httpClient, IConfiguration configuration, ILogger<ClaudeApiService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
        _resiliencePipeline = CrearPipelineResiliencia();
    }

    public async Task<ClaudeAnalisisResultadoDto> AnalizarDocumentoAsync(
        string textoDocumento,
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDocumento,
        string idioma = "es",
        CancellationToken cancellationToken = default)
    {
        DocumentoSegmentadoDto segmentado = PdfExtractorService.SegmentarTextoExtraido(textoDocumento, tipoDocumento);
        if (segmentado.EsDocumentoLargo)
        {
            return await AnalizarDocumentoMapReduceAsync(segmentado, proposito, tipoDocumento, idioma, null, cancellationToken);
        }

        (string apiKey, string requestJson) = ConstruirSolicitud(textoDocumento, proposito, tipoDocumento, idioma);

        var stopwatch = Stopwatch.StartNew();

        using HttpResponseMessage response = await _resiliencePipeline.ExecuteAsync(
            async token => await EnviarPeticionHttpAsync(apiKey, requestJson, HttpCompletionOption.ResponseContentRead, false, token),
            cancellationToken);

        string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        stopwatch.Stop();

        _logger.LogInformation(
            "Llamada a la API de Anthropic finalizada. Estado HTTP: {Estado}. Duración: {DuracionMs} ms.",
            (int)response.StatusCode,
            stopwatch.ElapsedMilliseconds);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("La API de Anthropic devolvió el estado {Estado}. Detalle: {Detalle}.", (int)response.StatusCode, responseBody);
            throw new HttpRequestException(
                $"La API de Anthropic devolvió el estado {(int)response.StatusCode} ({response.ReasonPhrase}). Detalle: {responseBody}");
        }

        return DeserializarRespuestaCompleta(responseBody, stopwatch.ElapsedMilliseconds);
    }

    public async Task<ClaudeAnalisisResultadoDto> AnalizarDocumentoStreamingAsync(
        string textoDocumento,
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDocumento,
        Func<ProgresoAnalisisDto, Task> onProgreso,
        string idioma = "es",
        CancellationToken cancellationToken = default)
    {
        DocumentoSegmentadoDto segmentado = PdfExtractorService.SegmentarTextoExtraido(textoDocumento, tipoDocumento);
        if (segmentado.EsDocumentoLargo)
        {
            return await AnalizarDocumentoMapReduceAsync(segmentado, proposito, tipoDocumento, idioma, onProgreso, cancellationToken);
        }

        (string apiKey, string requestJsonBase) = ConstruirSolicitud(textoDocumento, proposito, tipoDocumento, idioma);
        return await EjecutarStreamingAsync(apiKey, requestJsonBase, onProgreso, idioma, cancellationToken);
    }

    public async Task<ClaudeAnalisisResultadoDto> AnalizarPdfNativoAsync(
        byte[] pdfBytes,
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDocumento,
        Func<ProgresoAnalisisDto, Task>? onProgreso = null,
        string idioma = "es",
        CancellationToken cancellationToken = default)
    {
        if (pdfBytes is null || pdfBytes.Length == 0)
        {
            throw new ArgumentException("El contenido del PDF está vacío.", nameof(pdfBytes));
        }

        string apiKey = ObtenerApiKey();
        string modelo = ObtenerModeloPrincipal();
        int maxTokens = ObtenerMaxTokens();
        string base64Pdf = Convert.ToBase64String(pdfBytes);

        var requestPayload = new
        {
            model = modelo,
            max_tokens = maxTokens,
            system = new object[]
            {
                new
                {
                    type = "text",
                    text = LegalPromptBuilder.ConstruirSystemPromptBase(),
                    cache_control = new { type = "ephemeral" }
                },
                new
                {
                    type = "text",
                    text = LegalPromptBuilder.ConstruirSystemPromptDinamico(proposito, tipoDocumento, idioma)
                }
            },
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new
                        {
                            type = "document",
                            source = new
                            {
                                type = "base64",
                                media_type = "application/pdf",
                                data = base64Pdf
                            }
                        },
                        new
                        {
                            type = "text",
                            text = LegalPromptBuilder.ConstruirUserPrompt(
                                "Analiza integralmente el documento PDF adjunto mediante lectura visual directa de todas sus páginas.")
                        }
                    }
                }
            }
        };

        string requestJsonBase = JsonSerializer.Serialize(requestPayload, JsonOptions);
        _logger.LogInformation(
            "Iniciando lectura visual nativa de PDF en Anthropic (modelo: {Modelo}, bytes: {Bytes}, max_tokens: {MaxTokens}).",
            modelo,
            pdfBytes.Length,
            maxTokens);

        if (onProgreso is not null)
        {
            return await EjecutarStreamingAsync(apiKey, requestJsonBase, onProgreso, idioma, cancellationToken);
        }

        var stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response = await _resiliencePipeline.ExecuteAsync(
            async token => await EnviarPeticionHttpAsync(apiKey, requestJsonBase, HttpCompletionOption.ResponseContentRead, false, token),
            cancellationToken);

        string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("La API de Anthropic (PDF nativo) devolvió el estado {Estado}. Detalle: {Detalle}.", (int)response.StatusCode, responseBody);
            throw new HttpRequestException(
                $"La API de Anthropic devolvió el estado {(int)response.StatusCode} ({response.ReasonPhrase}). Detalle: {responseBody}");
        }

        return DeserializarRespuestaCompleta(responseBody, stopwatch.ElapsedMilliseconds);
    }

    private async Task<ClaudeAnalisisResultadoDto> EjecutarStreamingAsync(
        string apiKey,
        string requestJsonBase,
        Func<ProgresoAnalisisDto, Task> onProgreso,
        string idioma,
        CancellationToken cancellationToken)
    {
        string requestJson = InsertarStreamTrue(requestJsonBase);

        var stopwatch = Stopwatch.StartNew();
        var textoAcumulado = new StringBuilder();
        int inputTokens = 0;
        int outputTokens = 0;
        int cacheCreationTokens = 0;
        int cacheReadTokens = 0;

        using HttpResponseMessage response = await _resiliencePipeline.ExecuteAsync(
            async token => await EnviarPeticionHttpAsync(apiKey, requestJson, HttpCompletionOption.ResponseHeadersRead, true, token),
            cancellationToken);

        bool en = !string.IsNullOrWhiteSpace(idioma) && idioma.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase);

        await onProgreso(new ProgresoAnalisisDto
        {
            Etapa = "analyzing",
            Porcentaje = 2,
            Mensaje = en ? "Reasoning about the document..." : "Razonando sobre el documento..."
        });

        if (!response.IsSuccessStatusCode)
        {
            string errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("La API de Anthropic devolvió el estado {Estado}. Detalle: {Detalle}.", (int)response.StatusCode, errorBody);
            throw new HttpRequestException(
                $"La API de Anthropic devolvió el estado {(int)response.StatusCode} ({response.ReasonPhrase}). Detalle: {errorBody}");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? stopReason = null;
        string? line;
        long caracteresTexto = 0;
        int progresoReportado = -1;

        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                continue;
            }

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            string data = line["data:".Length..].Trim();
            if (data == "[DONE]")
            {
                break;
            }

            DatosEventoStreaming dataParcial = ProcesarDataEvento(data);

            if (dataParcial.Evento == "message_start" && dataParcial.Message?.Usage is { } startUsage)
            {
                if (startUsage.InputTokens is int it) inputTokens = it;
                if (startUsage.CacheCreationInputTokens is int cc) cacheCreationTokens = cc;
                if (startUsage.CacheReadInputTokens is int cr) cacheReadTokens = cr;
            }
            else if (dataParcial.Evento == "content_block_delta")
            {
                if (dataParcial.Delta?.Tipo == "text_delta" && dataParcial.Delta.Texto is not null)
                {
                    textoAcumulado.Append(dataParcial.Delta.Texto);
                    caracteresTexto += dataParcial.Delta.Texto.Length;
                }
            }
            else if (dataParcial.Evento == "message_delta")
            {
                stopReason = dataParcial.Delta?.StopReason ?? stopReason;
                if (dataParcial.Uso?.OutputTokens is int ot)
                {
                    outputTokens = ot;
                }
            }

            int progreso = CalcularProgreso(caracteresTexto);
            if (progreso > progresoReportado)
            {
                progresoReportado = progreso;
                await onProgreso(new ProgresoAnalisisDto
                {
                    Etapa = "analyzing",
                    Porcentaje = progreso,
                    Mensaje = en ? "Generating legal report..." : "Generando el informe jurídico..."
                });
            }
        }

        stopwatch.Stop();

        string contenido = textoAcumulado.ToString();
        if (string.IsNullOrWhiteSpace(contenido))
        {
            throw new InvalidOperationException("La respuesta de la API de Anthropic no contenía un bloque de texto válido.");
        }

        if (stopReason == "max_tokens")
        {
            _logger.LogWarning(
                "Respuesta truncada por max_tokens en streaming tras {DuracionMs} ms (outputTokens: {OutputTokens}).",
                stopwatch.ElapsedMilliseconds,
                outputTokens);
            throw new InvalidOperationException(
                "El documento es demasiado extenso y el análisis superó el límite máximo de tokens de salida (max_tokens). Ajusta Anthropic:MaxTokens o divide el documento.");
        }

        _logger.LogInformation(
            "Análisis streaming completado en {DuracionMs} ms. Tokens: entrada {InputTokens}, cache_write {CacheCreationTokens}, cache_read {CacheReadTokens}, salida {OutputTokens}.",
            stopwatch.ElapsedMilliseconds,
            inputTokens,
            cacheCreationTokens,
            cacheReadTokens,
            outputTokens);

        AnalisisResultadoJsonDto resultado = DeserializarJson(contenido);

        return new ClaudeAnalisisResultadoDto
        {
            Resultado = resultado,
            InputTokens = inputTokens + cacheCreationTokens + cacheReadTokens,
            OutputTokens = outputTokens
        };
    }

    private (string apiKey, string requestJson) ConstruirSolicitud(
        string textoDocumento,
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDocumento,
        string idioma = "es")
    {
        string userPrompt = LegalPromptBuilder.ConstruirUserPrompt(textoDocumento);
        return ConstruirSolicitudConUserPrompt(userPrompt, proposito, tipoDocumento, idioma);
    }

    private (string apiKey, string requestJson) ConstruirSolicitudConUserPrompt(
        string userPrompt,
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDocumento,
        string idioma = "es")
    {
        string apiKey = ObtenerApiKey();
        string modelo = ObtenerModeloPrincipal();
        int maxTokens = ObtenerMaxTokens();

        var request = new AnthropicRequest
        {
            Model = modelo,
            MaxTokens = maxTokens,
            System =
            [
                new AnthropicSystemBlock
                {
                    Type = "text",
                    Text = LegalPromptBuilder.ConstruirSystemPromptBase(),
                    CacheControl = new AnthropicCacheControl { Type = "ephemeral" }
                },
                new AnthropicSystemBlock
                {
                    Type = "text",
                    Text = LegalPromptBuilder.ConstruirSystemPromptDinamico(proposito, tipoDocumento, idioma)
                }
            ],
            Messages =
            [
                new AnthropicMessage { Role = "user", Content = userPrompt }
            ]
        };

        _logger.LogInformation("Iniciando llamada a la API de Anthropic (modelo: {Modelo}, max_tokens: {MaxTokens}).", modelo, maxTokens);

        return (apiKey, JsonSerializer.Serialize(request, JsonOptions));
    }

    private async Task<ClaudeAnalisisResultadoDto> AnalizarDocumentoMapReduceAsync(
        DocumentoSegmentadoDto segmentado,
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDocumento,
        string idioma,
        Func<ProgresoAnalisisDto, Task>? onProgreso,
        CancellationToken cancellationToken)
    {
        string apiKey = ObtenerApiKey();
        string modeloRapido = ObtenerModeloRapido();
        string modeloPrincipal = ObtenerModeloPrincipal();
        bool en = !string.IsNullOrWhiteSpace(idioma) && idioma.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase);

        _logger.LogInformation(
            "Iniciando pipeline Map-Reduce para documento extenso ({Paginas} páginas, {TotalLotes} lotes, FastModel={FastModel}, Model={Model}).",
            segmentado.TotalPaginas,
            segmentado.Lotes.Count,
            modeloRapido,
            modeloPrincipal);

        if (onProgreso is not null)
        {
            await onProgreso(new ProgresoAnalisisDto
            {
                Etapa = "analyzing",
                Porcentaje = 25,
                Mensaje = en
                    ? $"Extracting sections in parallel (0/{segmentado.Lotes.Count})..."
                    : $"Extrayendo lotes del documento (0/{segmentado.Lotes.Count})..."
            });
        }

        var swMap = Stopwatch.StartNew();
        var resultadosLotes = new MapLoteResultadoDto[segmentado.Lotes.Count];
        int mapInputTokens = 0;
        int mapCacheCreationTokens = 0;
        int mapCacheReadTokens = 0;
        int mapOutputTokens = 0;
        int lotesCompletados = 0;

        using var semaforo = new SemaphoreSlim(ConcurrenciaMap, ConcurrenciaMap);
        using var progresoLock = new SemaphoreSlim(1, 1);

        Task[] tareasMap = segmentado.Lotes.Select((lote, idx) => Task.Run(async () =>
        {
            await semaforo.WaitAsync(cancellationToken);
            try
            {
                var reqMap = new AnthropicRequest
                {
                    Model = modeloRapido,
                    MaxTokens = MaxTokensMap,
                    System =
                    [
                        new AnthropicSystemBlock
                        {
                            Type = "text",
                            Text = LegalPromptBuilder.ConstruirSystemPromptMapBase(),
                            CacheControl = new AnthropicCacheControl { Type = "ephemeral" }
                        }
                    ],
                    Messages =
                    [
                        new AnthropicMessage
                        {
                            Role = "user",
                            Content = LegalPromptBuilder.ConstruirUserPromptMap(lote, idx + 1, segmentado.Lotes.Count)
                        }
                    ]
                };

                string mapJson = JsonSerializer.Serialize(reqMap, JsonOptions);
                using HttpResponseMessage res = await _resiliencePipeline.ExecuteAsync(
                    async token => await EnviarPeticionHttpAsync(apiKey, mapJson, HttpCompletionOption.ResponseContentRead, false, token),
                    cancellationToken);

                string body = await res.Content.ReadAsStringAsync(cancellationToken);
                if (!res.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        $"Error en fase Map (lote {idx + 1}/{segmentado.Lotes.Count}) [{(int)res.StatusCode}]: {body}");
                }

                AnthropicResponse parsed = JsonSerializer.Deserialize<AnthropicResponse>(body, JsonOptions)
                    ?? throw new InvalidOperationException($"No se pudo deserializar respuesta Map del lote {idx + 1}.");

                string texto = parsed.Content.FirstOrDefault(b =>
                    string.Equals(b.Type, "text", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(b.Text))?.Text
                    ?? "{}";

                string jsonObjeto = ExtraerObjetoJson(LimpiarFencesMarkdown(texto));
                resultadosLotes[idx] = JsonSerializer.Deserialize<MapLoteResultadoDto>(jsonObjeto, JsonOptions)
                    ?? new MapLoteResultadoDto();

                if (parsed.Usage is { } usage)
                {
                    Interlocked.Add(ref mapInputTokens, usage.InputTokens);
                    Interlocked.Add(ref mapCacheCreationTokens, usage.CacheCreationInputTokens);
                    Interlocked.Add(ref mapCacheReadTokens, usage.CacheReadInputTokens);
                    Interlocked.Add(ref mapOutputTokens, usage.OutputTokens);
                }

                int hechos = Interlocked.Increment(ref lotesCompletados);
                if (onProgreso is not null)
                {
                    int pct = 25 + (int)Math.Round(50.0 * hechos / segmentado.Lotes.Count);
                    await progresoLock.WaitAsync(cancellationToken);
                    try
                    {
                        await onProgreso(new ProgresoAnalisisDto
                        {
                            Etapa = "analyzing",
                            Porcentaje = Math.Clamp(pct, 25, 75),
                            Mensaje = en
                                ? $"Analyzing sections ({hechos}/{segmentado.Lotes.Count})..."
                                : $"Analizando secciones ({hechos}/{segmentado.Lotes.Count})..."
                        });
                    }
                    finally
                    {
                        progresoLock.Release();
                    }
                }
            }
            finally
            {
                semaforo.Release();
            }
        }, cancellationToken)).ToArray();

        await Task.WhenAll(tareasMap);
        swMap.Stop();

        var anotacionesConsolidado = new List<AnotacionDto>();
        var tradicionConsolidado = new List<TradicionActoDto>();
        var titularesConsolidado = new List<TitularDto>();
        var nombresTitulares = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MapLoteResultadoDto lote in resultadosLotes)
        {
            if (lote.Anotaciones is { Count: > 0 }) anotacionesConsolidado.AddRange(lote.Anotaciones);
            if (lote.TradicionActos is { Count: > 0 }) tradicionConsolidado.AddRange(lote.TradicionActos);
            if (lote.TitularesDetectados is { Count: > 0 })
            {
                foreach (TitularDto titular in lote.TitularesDetectados)
                {
                    string clave = $"{titular.Nombre?.Trim()}|{titular.Identificacion?.Trim()}";
                    if (!string.IsNullOrWhiteSpace(titular.Nombre) && nombresTitulares.Add(clave))
                    {
                        titularesConsolidado.Add(titular);
                    }
                }
            }
        }

        string consolidadoJson = JsonSerializer.Serialize(new
        {
            Anotaciones = anotacionesConsolidado,
            TradicionActos = tradicionConsolidado,
            TitularesDetectados = titularesConsolidado
        }, JsonOptions);

        _logger.LogInformation(
            "Fase Map completada en {DuracionMs} ms ({Lotes} lotes, {Anotaciones} anotaciones). Tokens Map [{Modelo}]: in={InputTokens}, cache_write={CacheWrite}, cache_read={CacheRead}, out={OutputTokens}.",
            swMap.ElapsedMilliseconds,
            segmentado.Lotes.Count,
            anotacionesConsolidado.Count,
            modeloRapido,
            mapInputTokens,
            mapCacheCreationTokens,
            mapCacheReadTokens,
            mapOutputTokens);

        if (onProgreso is not null)
        {
            await onProgreso(new ProgresoAnalisisDto
            {
                Etapa = "analyzing",
                Porcentaje = 78,
                Mensaje = en ? "Synthesizing legal opinion..." : "Consolidando dictamen jurídico..."
            });
        }

        var swReduce = Stopwatch.StartNew();
        string reduceUserPrompt = LegalPromptBuilder.ConstruirUserPromptReduce(
            segmentado.CabeceraFolio,
            consolidadoJson,
            segmentado.TotalPaginas);
        (_, string reduceRequestJson) = ConstruirSolicitudConUserPrompt(reduceUserPrompt, proposito, tipoDocumento, idioma);

        using HttpResponseMessage reduceResponse = await _resiliencePipeline.ExecuteAsync(
            async token => await EnviarPeticionHttpAsync(apiKey, reduceRequestJson, HttpCompletionOption.ResponseContentRead, false, token),
            cancellationToken);

        string reduceBody = await reduceResponse.Content.ReadAsStringAsync(cancellationToken);
        swReduce.Stop();

        if (!reduceResponse.IsSuccessStatusCode)
        {
            _logger.LogError("Error en fase Reduce [{Estado}]: {Detalle}", (int)reduceResponse.StatusCode, reduceBody);
            throw new HttpRequestException(
                $"La API de Anthropic devolvió el estado {(int)reduceResponse.StatusCode} en fase Reduce. Detalle: {reduceBody}");
        }

        ClaudeAnalisisResultadoDto reduceResultado = DeserializarRespuestaCompleta(reduceBody, swReduce.ElapsedMilliseconds);
        if (reduceResultado.Resultado.Anotaciones.Count == 0 && anotacionesConsolidado.Count > 0)
        {
            reduceResultado.Resultado.Anotaciones = anotacionesConsolidado;
        }
        if (reduceResultado.Resultado.TradicionActos.Count == 0 && tradicionConsolidado.Count > 0)
        {
            reduceResultado.Resultado.TradicionActos = tradicionConsolidado;
        }
        if (reduceResultado.Resultado.Titulares.Count == 0 && titularesConsolidado.Count > 0)
        {
            reduceResultado.Resultado.Titulares = titularesConsolidado;
        }

        if (onProgreso is not null)
        {
            await onProgreso(new ProgresoAnalisisDto
            {
                Etapa = "analyzing",
                Porcentaje = 90,
                Mensaje = en ? "Finalizing legal report..." : "Finalizando dictamen jurídico..."
            });
        }

        int totalMapInput = mapInputTokens + mapCacheCreationTokens + mapCacheReadTokens;
        _logger.LogInformation(
            "FinOps Map-Reduce: Map({FastModel}) in={MapIn}, out={MapOut} | Reduce({Model}) in={ReduceIn}, out={ReduceOut}.",
            modeloRapido,
            totalMapInput,
            mapOutputTokens,
            modeloPrincipal,
            reduceResultado.InputTokens,
            reduceResultado.OutputTokens);

        return new ClaudeAnalisisResultadoDto
        {
            Resultado = reduceResultado.Resultado,
            InputTokens = totalMapInput + reduceResultado.InputTokens,
            OutputTokens = mapOutputTokens + reduceResultado.OutputTokens
        };
    }

    private string ObtenerApiKey()
    {
        string apiKey = _configuration["Anthropic:ApiKey"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogError("Clave de API de Anthropic ausente en la configuración ('Anthropic:ApiKey').");
            throw new InvalidOperationException("La clave de API de Anthropic no está configurada. Verifica la variable Anthropic__ApiKey en el servidor.");
        }
        return apiKey;
    }

    private string ObtenerModeloPrincipal()
    {
        string? modelo = _configuration["Anthropic:Model"];
        return string.IsNullOrWhiteSpace(modelo) ? ModeloPorDefecto : modelo;
    }

    private string ObtenerModeloRapido()
    {
        string? modelo = _configuration["Anthropic:FastModel"];
        return string.IsNullOrWhiteSpace(modelo) ? ModeloRapidoPorDefecto : modelo;
    }

    private async Task<HttpResponseMessage> EnviarPeticionHttpAsync(
        string apiKey,
        string requestJson,
        HttpCompletionOption completionOption,
        bool acceptSse,
        CancellationToken cancellationToken)
    {
        using var requestContent = new StringContent(requestJson, Encoding.UTF8, "application/json");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = requestContent
        };
        httpRequest.Headers.Add("x-api-key", apiKey);
        httpRequest.Headers.Add("anthropic-version", AnthropicVersion);
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptSse ? "text/event-stream" : "application/json"));

        return await _httpClient.SendAsync(httpRequest, completionOption, cancellationToken);
    }

    private static string InsertarStreamTrue(string requestJson)
    {
        using var doc = JsonDocument.Parse(requestJson);
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in doc.RootElement.EnumerateObject())
            {
                property.WriteTo(writer);
            }
            writer.WriteBoolean("stream", true);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private ClaudeAnalisisResultadoDto DeserializarRespuestaCompleta(string responseBody, long duracionMs)
    {
        AnthropicResponse parsed = JsonSerializer.Deserialize<AnthropicResponse>(responseBody, JsonOptions)
            ?? throw new InvalidOperationException("La respuesta de la API de Anthropic no pudo deserializarse.");

        AnalisisResultadoJsonDto resultado = DeserializarResultado(parsed);

        int inputTokens = parsed.Usage?.InputTokens ?? 0;
        int cacheCreation = parsed.Usage?.CacheCreationInputTokens ?? 0;
        int cacheRead = parsed.Usage?.CacheReadInputTokens ?? 0;
        int outputTokens = parsed.Usage?.OutputTokens ?? 0;

        _logger.LogInformation(
            "Análisis de Anthropic completado en {DuracionMs} ms. Tokens: entrada {InputTokens}, cache_write {CacheCreationTokens}, cache_read {CacheReadTokens}, salida {OutputTokens}.",
            duracionMs,
            inputTokens,
            cacheCreation,
            cacheRead,
            outputTokens);

        return new ClaudeAnalisisResultadoDto
        {
            Resultado = resultado,
            InputTokens = inputTokens + cacheCreation + cacheRead,
            OutputTokens = outputTokens
        };
    }

    private static AnalisisResultadoJsonDto DeserializarResultado(AnthropicResponse parsed)
    {
        string contenido = parsed.Content.FirstOrDefault(bloque =>
                string.Equals(bloque.Type, "text", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(bloque.Text))
            ?.Text
            ?? throw new InvalidOperationException("La respuesta de la API de Anthropic no contenía un bloque de texto válido (content[].text).");

        if (parsed.StopReason == "max_tokens")
        {
            throw new InvalidOperationException(
                "El documento es demasiado extenso y el análisis superó el límite máximo de tokens de salida (max_tokens). Ajusta Anthropic:MaxTokens o divide el documento.");
        }

        return DeserializarJson(contenido);
    }

    private static AnalisisResultadoJsonDto DeserializarJson(string contenido)
    {
        string jsonLimpio = LimpiarFencesMarkdown(contenido);
        string jsonObjeto = ExtraerObjetoJson(jsonLimpio);

        try
        {
            return JsonSerializer.Deserialize<AnalisisResultadoJsonDto>(jsonObjeto, JsonOptions)
                ?? throw new InvalidOperationException("La respuesta de la API de Anthropic no pudo deserializarse en el esquema esperado.");
        }
        catch (JsonException ex)
        {
            if (PareceJsonTruncado(jsonObjeto))
            {
                throw new InvalidOperationException(
                    "La respuesta JSON de la IA quedó truncada o incompleta antes de cerrar su estructura. Intenta nuevamente o reduce la extensión del documento.",
                    ex);
            }

            throw new InvalidOperationException(
                $"La API de Anthropic devolvió un JSON inválido que no cumple el esquema AnalisisResultadoJsonDto. Detalle: {ex.Message}",
                ex);
        }
    }

    private static string ExtraerObjetoJson(string texto)
    {
        int inicio = texto.IndexOf('{');
        int fin = texto.LastIndexOf('}');
        if (inicio >= 0 && fin > inicio)
        {
            return texto[inicio..(fin + 1)];
        }
        return texto;
    }

    private static bool PareceJsonTruncado(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        int balance = 0;
        bool dentroCadena = false;
        bool escapado = false;

        foreach (char c in json)
        {
            if (escapado)
            {
                escapado = false;
                continue;
            }
            if (c == '\\' && dentroCadena)
            {
                escapado = true;
                continue;
            }
            if (c == '"')
            {
                dentroCadena = !dentroCadena;
                continue;
            }
            if (dentroCadena)
            {
                continue;
            }
            if (c == '{') balance++;
            else if (c == '}') balance--;
        }

        return balance != 0 || dentroCadena || !json.TrimEnd().EndsWith('}');
    }

    private static DatosEventoStreaming ProcesarDataEvento(string data)
    {
        try
        {
            return JsonSerializer.Deserialize<DatosEventoStreaming>(data, JsonOptions) ?? new DatosEventoStreaming();
        }
        catch (JsonException ex)
        {
            throw new JsonException($"No se pudo procesar un evento del streaming de Anthropic. Detalle: {ex.Message}", ex);
        }
    }

    private static int CalcularProgreso(long caracteresTexto)
    {
        int progreso = (int)(caracteresTexto / 35);
        return Math.Clamp(progreso, 0, MaxProgresoEstimado);
    }

    private int ObtenerMaxTokens()
    {
        string? valor = _configuration["Anthropic:MaxTokens"];
        if (int.TryParse(valor, out int result) && result > 0)
        {
            return result;
        }
        return MaxTokensDefault;
    }

    private static bool EsEstadoTransitorioAnthropic(HttpStatusCode statusCode)
    {
        int code = (int)statusCode;
        return statusCode == HttpStatusCode.TooManyRequests
            || code == 500
            || code == 502
            || code == 503
            || code == 529;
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
                if (args.Outcome.Result is HttpResponseMessage res && EsEstadoTransitorioAnthropic(res.StatusCode))
                {
                    res.Dispose();
                    return ValueTask.FromResult(true);
                }
                return ValueTask.FromResult(false);
            },
            MaxRetryAttempts = 3,
            Delay = TimeSpan.FromSeconds(1),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true
        };

        return new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(retryOptions)
            .Build();
    }

    private static string LimpiarFencesMarkdown(string contenido)
    {
        string limpio = contenido.Trim();
        if (limpio.StartsWith("```", StringComparison.Ordinal))
        {
            int inicio = limpio.IndexOf('\n');
            limpio = inicio > 0 ? limpio[(inicio + 1)..] : limpio;
        }
        if (limpio.EndsWith("```", StringComparison.Ordinal))
        {
            int fin = limpio.LastIndexOf("```", StringComparison.Ordinal);
            limpio = limpio[..fin];
        }
        return limpio.Trim();
    }

    private sealed class AnthropicRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; set; }

        [JsonPropertyName("system")]
        public List<AnthropicSystemBlock> System { get; set; } = [];

        [JsonPropertyName("messages")]
        public List<AnthropicMessage> Messages { get; set; } = [];
    }

    private sealed class AnthropicSystemBlock
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "text";

        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;

        [JsonPropertyName("cache_control")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public AnthropicCacheControl? CacheControl { get; set; }
    }

    private sealed class AnthropicCacheControl
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "ephemeral";
    }

    private sealed class AnthropicMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;
    }

    private sealed class AnthropicResponse
    {
        [JsonPropertyName("stop_reason")]
        public string StopReason { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public List<AnthropicContentBlock> Content { get; set; } = [];

        [JsonPropertyName("usage")]
        public AnthropicUsage? Usage { get; set; }
    }

    private sealed class AnthropicContentBlock
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;
    }

    private sealed class AnthropicUsage
    {
        [JsonPropertyName("input_tokens")]
        public int InputTokens { get; set; }

        [JsonPropertyName("cache_creation_input_tokens")]
        public int CacheCreationInputTokens { get; set; }

        [JsonPropertyName("cache_read_input_tokens")]
        public int CacheReadInputTokens { get; set; }

        [JsonPropertyName("output_tokens")]
        public int OutputTokens { get; set; }
    }

    private sealed class DatosEventoStreaming
    {
        [JsonPropertyName("type")]
        public string? Evento { get; set; }

        [JsonPropertyName("delta")]
        public DeltaStreaming? Delta { get; set; }

        [JsonPropertyName("message")]
        public MensajeStreaming? Message { get; set; }

        [JsonPropertyName("usage")]
        public UsoStreaming? Uso { get; set; }
    }

    private sealed class DeltaStreaming
    {
        [JsonPropertyName("type")]
        public string? Tipo { get; set; }

        [JsonPropertyName("text")]
        public string? Texto { get; set; }

        [JsonPropertyName("stop_reason")]
        public string? StopReason { get; set; }
    }

    private sealed class MensajeStreaming
    {
        [JsonPropertyName("usage")]
        public UsoStreaming? Usage { get; set; }
    }

    private sealed class UsoStreaming
    {
        [JsonPropertyName("input_tokens")]
        public int? InputTokens { get; set; }

        [JsonPropertyName("cache_creation_input_tokens")]
        public int? CacheCreationInputTokens { get; set; }

        [JsonPropertyName("cache_read_input_tokens")]
        public int? CacheReadInputTokens { get; set; }

        [JsonPropertyName("output_tokens")]
        public int? OutputTokens { get; set; }
    }

    private sealed class MapLoteResultadoDto
    {
        public List<AnotacionDto> Anotaciones { get; set; } = [];
        public List<TradicionActoDto> TradicionActos { get; set; } = [];
        public List<TitularDto> TitularesDetectados { get; set; } = [];
    }
}
