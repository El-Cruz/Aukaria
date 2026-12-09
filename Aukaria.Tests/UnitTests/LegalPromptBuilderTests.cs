using Aukaria.Domain.Enums;
using Aukaria.Infrastructure.Services;
using Xunit;

namespace Aukaria.Tests.UnitTests;

public sealed class LegalPromptBuilderTests
{
    [Fact]
    public void ConstruirSystemPrompt_EnIngles_IncluyeRequisitoIdioma()
    {
        string prompt = LegalPromptBuilder.ConstruirSystemPrompt(
            PropositoAnalisis.CompraVenta,
            TipoDocumentoJuridico.CTL,
            "en");

        Assert.Contains("LANGUAGE REQUIREMENT (MANDATORY)", prompt);
        Assert.Contains("ENGLISH", prompt);
    }

    [Fact]
    public void ConstruirSystemPrompt_EnEspanol_NoIncluyeRequisitoIngles()
    {
        string prompt = LegalPromptBuilder.ConstruirSystemPrompt(
            PropositoAnalisis.CompraVenta,
            TipoDocumentoJuridico.CTL,
            "es");

        Assert.DoesNotContain("LANGUAGE REQUIREMENT (MANDATORY)", prompt);
    }

    [Theory]
    [InlineData(PropositoAnalisis.CompraVenta)]
    [InlineData(PropositoAnalisis.EstudioTitulosBancario)]
    public void ConstruirSystemPrompt_CompraVentaOBancario_ExcluyeLey1274YSismica(PropositoAnalisis proposito)
    {
        string prompt = LegalPromptBuilder.ConstruirSystemPrompt(
            proposito,
            TipoDocumentoJuridico.CTL,
            "es");

        Assert.DoesNotContain("Ley 1274", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sísmica", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConstruirSystemPrompt_ServidumbreLey1274_IncluyeLey1274YSismica()
    {
        string prompt = LegalPromptBuilder.ConstruirSystemPrompt(
            PropositoAnalisis.ServidumbreLey1274,
            TipoDocumentoJuridico.CTL,
            "es");

        Assert.Contains("Ley 1274", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sísmica", prompt, StringComparison.OrdinalIgnoreCase);
    }
}
