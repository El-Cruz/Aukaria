using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Aukaria.Application.Services;

/// <summary>
/// Utilidades deterministas compartidas para normalización de matrículas FMI,
/// limpieza de diacríticos y detección de texto ilegible por fuentes sin mapeo Unicode.
/// </summary>
public static class FolioTextoHelper
{
    private const int MinCaracteresAlfanumericos = 50;

    private static readonly Regex PatronPalabrasComunes = new(
        @"\b(DE|LA|EL|EN|DEL|CON|POR|PARA|THE|OF|AND|IN|FECHA|FOLIO|PREDIO|MATRICULA|ANOTACION|PROPIETARIO|REGISTRO|CERTIFICADO|VUR|ESCRITURA|ACTA|RESOLUCION)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PatronTokensAlfabeticos = new(
        @"[A-Za-zÁÉÍÓÚÜÑáéíóúüñ]{3,}",
        RegexOptions.CultureInvariant);

    public static string NormalizarFmi(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string sinEspacios = Regex.Replace(raw.Trim().ToUpperInvariant(), @"\s*[–—-]\s*", "-");
        return Regex.Replace(sinEspacios, @"\s+", "");
    }

    public static string RemoverDiacriticos(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return string.Empty;
        }

        string normalized = texto.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static bool EsTextoIlegible(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return true;
        }

        int nonWs = 0;
        int alphaNum = 0;
        int controlOrWeird = 0;

        foreach (char c in texto)
        {
            if (c is '\r' or '\n' or '\t' or ' ')
            {
                continue;
            }

            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                nonWs++;
                controlOrWeird++;
                continue;
            }

            nonWs++;
            if (char.IsLetterOrDigit(c))
            {
                alphaNum++;
            }
            else if (c is '<' or '=' or '>' or '[' or ']' or '^' or '_' or '`' or '{' or '|' or '}' or '~' or '\\' or ';')
            {
                controlOrWeird++;
            }
        }

        if (alphaNum < MinCaracteresAlfanumericos || nonWs == 0)
        {
            return true;
        }

        if ((double)controlOrWeird / nonWs > 0.08)
        {
            return true;
        }

        string sinDiacriticos = RemoverDiacriticos(texto);
        MatchCollection tokens = PatronTokensAlfabeticos.Matches(sinDiacriticos);
        if (tokens.Count >= 12)
        {
            int conVocal = 0;
            foreach (Match m in tokens)
            {
                if (m.Value.IndexOfAny(['a', 'e', 'i', 'o', 'u', 'A', 'E', 'I', 'O', 'U']) >= 0)
                {
                    conVocal++;
                }
            }

            if ((double)conVocal / tokens.Count < 0.50)
            {
                return true;
            }
        }

        if (nonWs >= 300 && !PatronPalabrasComunes.IsMatch(sinDiacriticos))
        {
            return true;
        }

        return false;
    }
}
