using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aukaria.Application.DTOs;
using Aukaria.Application.Exceptions;
using Aukaria.Application.Interfaces;
using Aukaria.Application.Services;
using Aukaria.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UglyToad.PdfPig;

namespace Aukaria.Infrastructure.Services;

public sealed class PdfExtractorService : IPdfExtractorService
{
    private const int MaxPaginasPreAnalisis = 5;
    private const int MaxPaginasPermitidas = 80;
    private const int MinCaracteresUtiles = 50;
    private const int PaginasPorLoteFallback = 10;
    private const int MaxPaginasPorLote = 12;
    private const int MaxCaracteresPorLote = 25000;
    private static readonly byte[] FirmaPdf = "%PDF-"u8.ToArray();

    private static readonly Regex PatronMarcadorPagina = new(
        @"^---\s*PAGE\s+(\d+)\s*---\s*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex PatronEncabezadoAnotacion = new(
        @"(?m)^\s*(?:ANOTACI[ÓO]N\s*[:#]|ANOTACI[ÓO]N\s+N(?:[°º]|R?O\.?)?\s*[:#]?\s*\d{1,4})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly ILogger<PdfExtractorService> _logger;

    public PdfExtractorService(ILogger<PdfExtractorService>? logger = null)
    {
        _logger = logger ?? NullLogger<PdfExtractorService>.Instance;
    }

    private static readonly Regex PatronFmiEtiquetado = new(
        @"(?:MATR[ÍI]CULA(?:\s+INMOBILIARIA)?|NRO\.?\s*MATR[ÍI]CULA|FMI|FOLIO(?:\s+DE\s+MATR[ÍI]CULA)?)[\s:]*[N°º#]?\s*[-–]?\s*([A-Z0-9]{1,3}\s*[-–]\s*\d{4,8})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronFmiSucio = new(
        @"\b([A-Z0-9]{3}\s*[-–]\s*\d{4,8})\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex PatronFmiPartes = new(
        @"(?<prefijo>[A-Z0-9]{1,3})[\s–-]*[-–][\s–-]*(?<digitos>\d{4,8})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronSenalFuerteClasificacion = new(
        @"(?:CERTIFICADO\s+DE\s+TRADICION|VENTANILLA\s+UNICA\s+REGISTRAL|ESCRITURA\s+PUBLICA|RESOLUCION|ACTO\s+ADMINISTRATIVO|OFICINA\s+DE\s+REGISTRO)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronCedulaCatastral = new(
        @"C[ÉE]DULA\s+CATASTRAL[\s:]*[N°º#]?[\s:]*([\d\s.\-]{8,30})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronNupre = new(
        @"\bNUPRE[\s:]*(\d{15,20})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronOrip = new(
        @"(?:ORIP|C[ÍI]RCULO\s+REGISTRAL)[\s:]*[N°º#]?[\s:]*(?:DE\s+)?([A-ZÁÉÍÓÚÑ][A-ZÁÉÍÓÚÑ0-9\.\-][A-ZÁÉÍÓÚÑ0-9\s\.\-]{2,40})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronNombrePredio = new(
        @"NOMBRE(?:\s+DEL)?\s+PREDIO[\s:]*([^\n]{3,80})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronMunicipio = new(
        @"MUNICIPIO(?:\s+O\s+VEREDA)?[\s:]*[N°º#]?[\s:]*(?:DE\s+)?([A-ZÁÉÍÓÚÑ][A-ZÁÉÍÓÚÑ\.\-][A-ZÁÉÍÓÚÑ0-9\s\.\-]{2,40})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronFechaExpedicion = new(
        @"(?:FECHA\s+DE\s+EXPEDICI[ÓO]N|IMPRESO\s+EL|EXPEDIDO\s+EL|FECHA\s+CERTIFICADO)[\s:]*([^\n]{6,45})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronEtiquetaSiguiente = new(
        @"(?:C[ÉE]DULA\s+CATASTRAL|MATR[ÍI]CULA\s+INMOBILIARIA|C[ÍI]RCULO\s+REGISTRAL|NOMBRE(?:\s+DEL)?\s+PREDIO|\bORIP\b|\bMUNICIPIO\b|\bANOTACION\b|\bNUPRE\b|\bCODIGO\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string NormalizarFmi(string? raw) => FolioTextoHelper.NormalizarFmi(raw);
    public static string RemoverDiacriticos(string? texto) => FolioTextoHelper.RemoverDiacriticos(texto);
    public static bool EsTextoIlegible(string? texto) => FolioTextoHelper.EsTextoIlegible(texto);

    public Task<ExtraccionPreAnalisisDto> ExtraerPreAnalisisAsync(Stream pdfStream, CancellationToken cancellationToken = default)
    {
        if (pdfStream.CanSeek)
        {
            pdfStream.Position = 0;
        }

        return Task.Run(() => ExtraerPreAnalisis(pdfStream, _logger), cancellationToken);
    }

    public Task<string> ExtraerTextoCompletoAsync(Stream pdfStream, CancellationToken cancellationToken = default)
    {
        if (pdfStream.CanSeek)
        {
            pdfStream.Position = 0;
        }

        return Task.Run(() => ExtraerTextoCompleto(pdfStream, _logger), cancellationToken);
    }

    private static ExtraccionPreAnalisisDto ExtraerPreAnalisis(Stream pdfStream, ILogger logger)
    {
        var sw = Stopwatch.StartNew();
        using PdfDocument pdf = AbrirPdfSeguro(pdfStream);

        int totalPaginas = pdf.NumberOfPages;
        if (totalPaginas > MaxPaginasPermitidas)
        {
            throw new PdfInvalidoException(
                $"El documento excede el límite máximo de {MaxPaginasPermitidas} páginas ({totalPaginas} páginas).");
        }

        int maxPaginas = Math.Min(totalPaginas, MaxPaginasPreAnalisis);

        var textoAcumulado = new StringBuilder();
        string? fmi = null;

        for (int i = 1; i <= maxPaginas; i++)
        {
            string textoPagina = pdf.GetPage(i).Text;
            textoAcumulado.AppendLine(textoPagina);

            if (fmi is null && !EsTextoIlegible(textoPagina))
            {
                fmi = ExtraerFmiNormalizado(textoPagina);
            }

            string acumuladoSinDiacriticos = RemoverDiacriticos(textoAcumulado.ToString());
            if (fmi is not null && PatronSenalFuerteClasificacion.IsMatch(acumuladoSinDiacriticos))
            {
                break;
            }
        }

        string texto = textoAcumulado.ToString();
        ValidarTextoSeleccionable(texto);
        sw.Stop();
        logger.LogInformation("Pre-análisis PDF extraído en {DuracionMs} ms ({Paginas} páginas totales).",
            sw.ElapsedMilliseconds, totalPaginas);

        if (EsTextoIlegible(texto))
        {
            logger.LogWarning("El PDF contiene texto no legible (posible fuente sin mapeo Unicode); se omitirá pre-análisis textual.");
            return new ExtraccionPreAnalisisDto
            {
                MatriculaFMI = string.Empty,
                TextoExtraido = string.Empty
            };
        }

        if (fmi is null)
        {
            fmi = ExtraerFmiNormalizado(texto);
        }

        string textoSinDiacriticos = RemoverDiacriticos(texto);
        return new ExtraccionPreAnalisisDto
        {
            MatriculaFMI = fmi ?? string.Empty,
            CedulaCatastral = NormalizarCatastral(ExtraerPrimera(textoSinDiacriticos, PatronCedulaCatastral)),
            Nupre = NormalizarMetadato(ExtraerPrimera(textoSinDiacriticos, PatronNupre)),
            Orip = NormalizarMetadato(ExtraerPrimera(textoSinDiacriticos, PatronOrip)),
            NombrePredio = NormalizarMetadato(ExtraerPrimera(textoSinDiacriticos, PatronNombrePredio)),
            Municipio = NormalizarMetadato(ExtraerPrimera(textoSinDiacriticos, PatronMunicipio)),
            FechaExpedicionCertificado = ComparadorAnalisisService.ParsearFechaTexto(ExtraerPrimera(textoSinDiacriticos, PatronFechaExpedicion)),
            TextoExtraido = texto
        };
    }

    private static string? ExtraerFmiNormalizado(string texto)
    {
        string sinDiacriticos = RemoverDiacriticos(texto);
        string? captura = ExtraerPrimera(sinDiacriticos, PatronFmiEtiquetado)
            ?? ExtraerPrimera(sinDiacriticos, PatronFmiSucio);
        if (captura is null)
        {
            return null;
        }

        Match partes = PatronFmiPartes.Match(captura);
        return partes.Success
            ? NormalizarFmi($"{partes.Groups["prefijo"].Value}-{partes.Groups["digitos"].Value}")
            : null;
    }

    private static string? ExtraerPrimera(string texto, Regex patron)
    {
        Match m = patron.Match(texto);
        return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Value) : null;
    }

    private static string NormalizarCatastral(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return string.Empty;
        }

        return Regex.Replace(Regex.Replace(valor.Trim(), @"\s+", ""), @"\.", "-");
    }

    private static string NormalizarMetadato(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return string.Empty;
        }

        valor = RecortarEnSiguienteEtiqueta(valor);
        return Regex.Replace(valor.Trim().TrimEnd(':'), @"\s+", " ").Trim().ToUpperInvariant();
    }

    private static string RecortarEnSiguienteEtiqueta(string valor)
    {
        Match etiqueta = PatronEtiquetaSiguiente.Match(valor);
        if (etiqueta.Success && etiqueta.Index > 0)
        {
            return valor[..etiqueta.Index];
        }

        return valor;
    }

    private static string ExtraerTextoCompleto(Stream pdfStream, ILogger logger)
    {
        var sw = Stopwatch.StartNew();
        using PdfDocument pdf = AbrirPdfSeguro(pdfStream);

        int totalPaginas = pdf.NumberOfPages;
        if (totalPaginas > MaxPaginasPermitidas)
        {
            throw new PdfInvalidoException(
                $"El documento excede el límite máximo de {MaxPaginasPermitidas} páginas ({totalPaginas} páginas).");
        }

        var sb = new StringBuilder();
        int caracteresUtiles = 0;
        foreach (var page in pdf.GetPages())
        {
            string textoPagina = page.Text ?? string.Empty;
            caracteresUtiles += ContarCaracteresAlfanumericos(textoPagina);
            sb.AppendLine($"--- PAGE {page.Number} ---");
            sb.AppendLine(textoPagina);
        }

        if (caracteresUtiles < MinCaracteresUtiles)
        {
            throw new PdfEscaneadoNoSoportadoException(
                "El PDF no contiene texto seleccionable (parece escaneado o basado en imágenes). Sube un PDF con texto seleccionable.");
        }

        sw.Stop();
        logger.LogInformation("Extracción PDF completa en {DuracionMs} ms ({Paginas} páginas, {CaracteresUtiles} chars útiles).",
            sw.ElapsedMilliseconds, totalPaginas, caracteresUtiles);

        return sb.ToString();
    }

    private static void ValidarTextoSeleccionable(string texto)
    {
        if (ContarCaracteresAlfanumericos(texto) < MinCaracteresUtiles)
        {
            throw new PdfEscaneadoNoSoportadoException(
                "El PDF no contiene texto seleccionable (parece escaneado o basado en imágenes). Sube un PDF con texto seleccionable.");
        }
    }

    private static int ContarCaracteresAlfanumericos(string texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return 0;
        }

        int count = 0;
        foreach (char c in texto)
        {
            if (char.IsLetterOrDigit(c))
            {
                count++;
            }
        }
        return count;
    }

    private static void ValidarCabeceraPdf(Stream pdfStream)
    {
        if (!pdfStream.CanSeek)
        {
            return;
        }

        pdfStream.Position = 0;
        Span<byte> header = stackalloc byte[FirmaPdf.Length];
        int totalLeidos = 0;
        while (totalLeidos < header.Length)
        {
            int leidos = pdfStream.Read(header[totalLeidos..]);
            if (leidos == 0)
            {
                break;
            }
            totalLeidos += leidos;
        }
        pdfStream.Position = 0;

        if (totalLeidos < FirmaPdf.Length || !header.SequenceEqual(FirmaPdf))
        {
            throw new PdfInvalidoException("El archivo adjuntado no tiene una cabecera PDF válida (%PDF-).");
        }
    }

    private static PdfDocument AbrirPdfSeguro(Stream pdfStream)
    {
        ValidarCabeceraPdf(pdfStream);

        try
        {
            return PdfDocument.Open(pdfStream);
        }
        catch (Exception ex) when (ex is not OperationCanceledException
                                       and not OutOfMemoryException
                                       and not StackOverflowException)
        {
            throw new PdfInvalidoException("El archivo adjuntado no es un PDF válido o está dañado.");
        }
    }

    public static DocumentoSegmentadoDto SegmentarTextoExtraido(
        string textoDocumento,
        TipoDocumentoJuridico tipoDocumento = TipoDocumentoJuridico.CTL)
    {
        if (string.IsNullOrWhiteSpace(textoDocumento))
        {
            return new DocumentoSegmentadoDto
            {
                TotalPaginas = 0,
                CabeceraFolio = string.Empty,
                Lotes = []
            };
        }

        MatchCollection paginasMatches = PatronMarcadorPagina.Matches(textoDocumento);
        int totalPaginas = paginasMatches.Count > 0 ? paginasMatches.Count : 1;

        if (totalPaginas <= DocumentoSegmentadoDto.UmbralPaginasDocumentoLargo)
        {
            return new DocumentoSegmentadoDto
            {
                TotalPaginas = totalPaginas,
                CabeceraFolio = textoDocumento,
                Lotes = [textoDocumento]
            };
        }

        string cabecera = ExtraerCabeceraFolio(textoDocumento, paginasMatches);
        MatchCollection anotacionMatches = PatronEncabezadoAnotacion.Matches(textoDocumento);

        List<string> lotes;
        if (anotacionMatches.Count >= 2 &&
            (tipoDocumento == TipoDocumentoJuridico.CTL || tipoDocumento == TipoDocumentoJuridico.VUR || tipoDocumento == TipoDocumentoJuridico.DocumentoInmobiliarioGeneral))
        {
            lotes = AgruparPorAnotaciones(textoDocumento, anotacionMatches);
        }
        else
        {
            lotes = AgruparPorPaginas(textoDocumento, paginasMatches);
        }

        if (lotes.Count == 0)
        {
            lotes.Add(textoDocumento);
        }

        return new DocumentoSegmentadoDto
        {
            TotalPaginas = totalPaginas,
            CabeceraFolio = cabecera,
            Lotes = lotes
        };
    }

    private static string ExtraerCabeceraFolio(string texto, MatchCollection paginasMatches)
    {
        Match primeraAnotacion = PatronEncabezadoAnotacion.Match(texto);
        if (primeraAnotacion.Success && primeraAnotacion.Index > 0)
        {
            string previo = texto[..primeraAnotacion.Index].Trim();
            if (previo.Length > 0 && previo.Length <= 12000)
            {
                return previo;
            }
        }

        if (paginasMatches.Count >= 3)
        {
            return texto[..paginasMatches[2].Index].Trim();
        }

        int limite = Math.Min(texto.Length, 8000);
        return texto[..limite].Trim();
    }

    private static List<string> AgruparPorAnotaciones(string texto, MatchCollection anotaciones)
    {
        var bloques = new List<string>(anotaciones.Count);
        for (int i = 0; i < anotaciones.Count; i++)
        {
            int inicio = anotaciones[i].Index;
            int fin = i + 1 < anotaciones.Count ? anotaciones[i + 1].Index : texto.Length;
            string segmento = texto[inicio..fin].Trim();
            if (!string.IsNullOrWhiteSpace(segmento))
            {
                bloques.Add(segmento);
            }
        }

        var lotes = new List<string>();
        var actual = new StringBuilder();
        int paginasEnLote = 0;

        foreach (string bloque in bloques)
        {
            int paginasBloque = PatronMarcadorPagina.Matches(bloque).Count;
            bool excedeTamano = actual.Length > 0 && actual.Length + bloque.Length > MaxCaracteresPorLote;
            bool excedePaginas = actual.Length > 0 && paginasEnLote + paginasBloque > MaxPaginasPorLote;

            if (excedeTamano || excedePaginas)
            {
                lotes.Add(actual.ToString().Trim());
                actual.Clear();
                paginasEnLote = 0;
            }

            if (actual.Length > 0)
            {
                actual.AppendLine();
                actual.AppendLine();
            }
            actual.Append(bloque);
            paginasEnLote += paginasBloque;
        }

        if (actual.Length > 0)
        {
            lotes.Add(actual.ToString().Trim());
        }

        return lotes;
    }

    private static List<string> AgruparPorPaginas(string texto, MatchCollection paginasMatches)
    {
        if (paginasMatches.Count == 0)
        {
            return [texto];
        }

        var lotes = new List<string>();
        for (int i = 0; i < paginasMatches.Count; i += PaginasPorLoteFallback)
        {
            int inicio = paginasMatches[i].Index;
            int indiceSiguiente = i + PaginasPorLoteFallback;
            int fin = indiceSiguiente < paginasMatches.Count ? paginasMatches[indiceSiguiente].Index : texto.Length;
            string segmento = texto[inicio..fin].Trim();
            if (!string.IsNullOrWhiteSpace(segmento))
            {
                lotes.Add(segmento);
            }
        }

        return lotes;
    }
}