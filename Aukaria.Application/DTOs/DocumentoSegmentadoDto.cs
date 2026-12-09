namespace Aukaria.Application.DTOs;

public sealed class DocumentoSegmentadoDto
{
    public const int UmbralPaginasDocumentoLargo = 15;

    public int TotalPaginas { get; init; }
    public string CabeceraFolio { get; init; } = string.Empty;
    public List<string> Lotes { get; init; } = [];
    public bool EsDocumentoLargo => TotalPaginas > UmbralPaginasDocumentoLargo;
}
