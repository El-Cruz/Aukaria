using System.Text;
using Aukaria.Application.DTOs;
using Aukaria.Application.Exceptions;
using Aukaria.Domain.Enums;
using Aukaria.Infrastructure.Services;
using Aukaria.Tests.Helpers;
using Xunit;

namespace Aukaria.Tests.UnitTests;

public sealed class PdfExtractorServiceTests
{
    private readonly PdfExtractorService _sut = new();

    [Fact]
    public async Task ExtraerPreAnalisisAsync_ArchivoSinCabeceraPdf_LanzaPdfInvalidoException()
    {
        using var stream = new MemoryStream(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00 });

        await Assert.ThrowsAsync<PdfInvalidoException>(() =>
            _sut.ExtraerPreAnalisisAsync(stream));
    }

    [Fact]
    public async Task ExtraerPreAnalisisAsync_PdfEscaneadoSinTexto_LanzaPdfEscaneadoNoSoportadoException()
    {
        byte[] pdfEscaneado = PdfTestHelper.GenerarPdfVacioEscaneado();
        using var stream = new MemoryStream(pdfEscaneado);

        await Assert.ThrowsAsync<PdfEscaneadoNoSoportadoException>(() =>
            _sut.ExtraerPreAnalisisAsync(stream));
    }

    [Fact]
    public async Task ExtraerTextoCompletoAsync_PdfEscaneadoSinTexto_LanzaPdfEscaneadoNoSoportadoException()
    {
        byte[] pdfEscaneado = PdfTestHelper.GenerarPdfVacioEscaneado();
        using var stream = new MemoryStream(pdfEscaneado);

        await Assert.ThrowsAsync<PdfEscaneadoNoSoportadoException>(() =>
            _sut.ExtraerTextoCompletoAsync(stream));
    }

    [Fact]
    public void SegmentarTextoExtraido_DocumentoCorto15Paginas_NoEsDocumentoLargoYDevuelveUnLote()
    {
        var sb = new StringBuilder();
        for (int i = 1; i <= 15; i++)
        {
            sb.AppendLine($"--- PAGE {i} ---");
            sb.AppendLine($"Contenido de la página {i} del certificado.");
        }

        DocumentoSegmentadoDto seg = PdfExtractorService.SegmentarTextoExtraido(sb.ToString(), TipoDocumentoJuridico.CTL);

        Assert.Equal(15, seg.TotalPaginas);
        Assert.False(seg.EsDocumentoLargo);
        Assert.Single(seg.Lotes);
    }

    [Fact]
    public void SegmentarTextoExtraido_Documento35PaginasConAnotaciones_RespetaLimitesAnotaciones()
    {
        var sb = new StringBuilder();
        sb.AppendLine("--- PAGE 1 ---");
        sb.AppendLine("CERTIFICADO DE TRADICION Y LIBERTAD FMI 50C-999999");

        for (int p = 2; p <= 35; p++)
        {
            sb.AppendLine($"--- PAGE {p} ---");
            sb.AppendLine($"ANOTACION: {(p - 1):D3} Fecha: 01-01-2020");
            sb.AppendLine(new string('A', 900));
        }

        DocumentoSegmentadoDto seg = PdfExtractorService.SegmentarTextoExtraido(sb.ToString(), TipoDocumentoJuridico.CTL);

        Assert.Equal(35, seg.TotalPaginas);
        Assert.True(seg.EsDocumentoLargo);
        Assert.True(seg.Lotes.Count >= 3);
        Assert.Contains("50C-999999", seg.CabeceraFolio);
        foreach (string lote in seg.Lotes)
        {
            Assert.StartsWith("ANOTACION:", lote);
        }
    }

    [Fact]
    public void SegmentarTextoExtraido_Documento32PaginasSinAnotaciones_DividePorPaginas()
    {
        var sb = new StringBuilder();
        for (int p = 1; p <= 32; p++)
        {
            sb.AppendLine($"--- PAGE {p} ---");
            sb.AppendLine($"Cláusula notarial de la escritura página {p}.");
        }

        DocumentoSegmentadoDto seg = PdfExtractorService.SegmentarTextoExtraido(sb.ToString(), TipoDocumentoJuridico.EscrituraPublica);

        Assert.Equal(32, seg.TotalPaginas);
        Assert.True(seg.EsDocumentoLargo);
        Assert.Equal(4, seg.Lotes.Count);
    }

    [Fact]
    public void Clasificar_TextoConTildesVur_ClasificaComoVur()
    {
        var classifier = new DocumentClassifierService();
        string texto = "Datos Básicos - Certificado de Tradición y Libertad\nNo. Consulta: 859468825\nN° Matrícula Inmobiliaría: 148-12347\nConsultas VUR\nhttps://www.vur.gov.co";

        ClasificacionDocumentoDto res = classifier.Clasificar(texto);

        Assert.Equal(TipoDocumentoJuridico.VUR, res.TipoDocumento);
    }

    [Fact]
    public void FolioTextoHelper_NormalizarFmi_NormalizaGuionesYEspacios()
    {
        Assert.Equal("50N-20825378", Aukaria.Application.Services.FolioTextoHelper.NormalizarFmi(" 50n – 20825378 "));
        Assert.Equal("148-12347", Aukaria.Application.Services.FolioTextoHelper.NormalizarFmi("148-12347"));
    }

    [Fact]
    public async Task DocumentosDePruebaReales_Vur2783Y2696_SeManejanCorrectamente()
    {
        string? carpeta = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Documentos de prueba")),
            @"c:\Workspace\Aukaria\Documentos de prueba"
        }.FirstOrDefault(Directory.Exists);

        if (carpeta is null)
        {
            return;
        }

        string path2783 = Path.Combine(carpeta, "06_ID_2783_FOLIO DE MATRÍCULA INMOBILIARIA (VUR).pdf");
        if (File.Exists(path2783))
        {
            await using var fs2783 = File.OpenRead(path2783);
            ExtraccionPreAnalisisDto pre2783 = await _sut.ExtraerPreAnalisisAsync(fs2783);
            var clasif2783 = new DocumentClassifierService().Clasificar(pre2783.TextoExtraido);

            Assert.Equal("148-12347", pre2783.MatriculaFMI);
            Assert.Equal(TipoDocumentoJuridico.VUR, clasif2783.TipoDocumento);
            Assert.False(PdfExtractorService.EsTextoIlegible(pre2783.TextoExtraido));
        }

        string path2696 = Path.Combine(carpeta, "06_ID_2696_FOLIO DE MATRÍCULA INMOBILIARIA (VUR).pdf");
        if (File.Exists(path2696))
        {
            await using var fsPre = File.OpenRead(path2696);
            ExtraccionPreAnalisisDto pre2696 = await _sut.ExtraerPreAnalisisAsync(fsPre);
            Assert.Equal(string.Empty, pre2696.MatriculaFMI);

            await using var fsFull = File.OpenRead(path2696);
            string texto2696 = await _sut.ExtraerTextoCompletoAsync(fsFull);
            Assert.True(PdfExtractorService.EsTextoIlegible(texto2696));
        }
    }
}
