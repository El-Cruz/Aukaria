namespace Aukaria.Application.Exceptions;

public sealed class PdfEscaneadoNoSoportadoException : Exception
{
    public PdfEscaneadoNoSoportadoException(string message) : base(message)
    {
    }
}
