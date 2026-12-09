using Aukaria.Application.DTOs.JsonSchema;
using Aukaria.Domain.Enums;
using Aukaria.Domain.Models;

namespace Aukaria.Application.Mappers;

public static class AnalisisPredialMapper
{
    public const string ObservacionAmbientalRunapEs =
        "Verificación en RUNAP: Se recomienda validar de forma preventiva la ubicación geográfica del predio en el portal oficial del RUNAP (Registro Único Nacional de Áreas Protegidas), a fin de descartar solapamientos con zonas de conservación estricta o parques naturales no susceptibles de intervención.";

    public const string ObservacionAmbientalRunapEn =
        "RUNAP Verification: It is recommended to verify the property's geographic location on the official RUNAP portal (National Registry of Protected Areas) to rule out overlaps with strict conservation zones or natural parks.";

    public const string ExclusionResponsabilidadEs =
        "Alcance del Estudio y Antecedentes: El presente diagnóstico constituye un análisis estrictamente registral y catastral. La plataforma y el equipo consultor no realizan consultas ni validaciones en bases de datos judiciales, antecedentes penales ni listas restrictivas (OFAC), recayendo la debida diligencia sobre las partes que suscriban eventuales acuerdos o negociaciones directas.";

    public const string ExclusionResponsabilidadEn =
        "Scope of Study & Background: This diagnosis constitutes a strictly cadastral and registry-based review. The platform and consulting team do not query judicial databases, criminal records, or restrictive lists (OFAC); due diligence rests on the parties entering into any direct agreements or negotiations.";

    public static void AplicarClausulasDeterministas(AnalisisResultadoJsonDto dto, string idioma = "es")
    {
        if (dto is null) return;
        bool en = !string.IsNullOrWhiteSpace(idioma) && idioma.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(dto.ObservacionAmbiental))
        {
            dto.ObservacionAmbiental = en ? ObservacionAmbientalRunapEn : ObservacionAmbientalRunapEs;
        }

        if (string.IsNullOrWhiteSpace(dto.ExclusionResponsabilidad))
        {
            dto.ExclusionResponsabilidad = en ? ExclusionResponsabilidadEn : ExclusionResponsabilidadEs;
        }
    }

    public static DiagnosticoPredialModel ToDomainModel(this AnalisisResultadoJsonDto dto)
    {
        if (dto is null) return new DiagnosticoPredialModel();

        return new DiagnosticoPredialModel
        {
            MatriculaFMI = dto.MatriculaFMI,
            ORIP = dto.ORIP,
            Departamento = dto.Departamento,
            Municipio = dto.Municipio,
            Vereda = dto.Vereda,
            NombrePredio = dto.NombrePredio,
            AreaRegistrada = dto.AreaRegistrada,
            PropietarioActual = dto.PropietarioActual,
            EstadoFolio = dto.EstadoFolio,
            Viabilidad = MapearViabilidad(dto.Viabilidad),
            ResumenEjecutivo = dto.ResumenEjecutivo,
            Anotaciones = dto.Anotaciones?.Select(a => new AnotacionModel
            {
                Numero = a.NumeroAnotacion,
                Fecha = a.Fecha,
                Tipo = a.Especificacion,
                Descripcion = a.NaturalezaJuridica,
                CodigoSnr = a.CodigoSnr,
                HechoRegistral = a.HechoRegistral,
                AnalisisJuridico = a.AnalisisJuridico,
                EsGravamen = a.EsGravamen,
                EsMedidaCautelar = a.EsMedidaCautelar
            }).ToList() ?? new List<AnotacionModel>(),
            AlertasJuridicas = dto.AlertasJuridicas?.Select(a => new AlertaJuridicaModel
            {
                Titulo = a.Titulo,
                NivelRiesgo = a.NivelRiesgo,
                Descripcion = a.Descripcion,
                Recomendacion = a.Recomendacion
            }).ToList() ?? new List<AlertaJuridicaModel>(),
            Observaciones = dto.Observaciones?.ToList() ?? new List<string>(),
            ObservacionAmbiental = string.IsNullOrWhiteSpace(dto.ObservacionAmbiental)
                ? ObservacionAmbientalRunapEs
                : dto.ObservacionAmbiental,
            ExclusionResponsabilidad = string.IsNullOrWhiteSpace(dto.ExclusionResponsabilidad)
                ? ExclusionResponsabilidadEs
                : dto.ExclusionResponsabilidad,
            NumeroEscritura = dto.NumeroEscritura,
            Notaria = dto.Notaria,
            CiudadNotaria = dto.CiudadNotaria,
            FechaEscritura = dto.FechaEscritura,
            Otorgantes = dto.Otorgantes?.ToList() ?? new List<string>(),
            Cuantia = dto.Cuantia,
            Linderos = dto.Linderos,
            CedulaCatastral = dto.CedulaCatastral,
            Nupre = dto.Nupre,
            FolioMatriz = dto.FolioMatriz,
            FoliosDerivados = dto.FoliosDerivados,
            FechaExpedicionCertificado = dto.FechaExpedicionCertificado,
            OrigenCabidaActual = dto.OrigenCabidaActual,
            ConclusionPredial = dto.ConclusionPredial,
            AreaSegunFmi = dto.AreaSegunFmi,
            AreaAdjudicacionInicial = dto.AreaAdjudicacionInicial,
            DesenglobesVentasParciales = dto.DesenglobesVentasParciales,
            AreaRemanenteReal = dto.AreaRemanenteReal,
            LinderosDescripcion = dto.LinderosDescripcion,
            SoporteDocumentalLinderos = dto.SoporteDocumentalLinderos,
            Titulares = dto.Titulares?.Select(t => new TitularModel
            {
                Nombre = t.Nombre,
                TipoDocumento = t.CondicionDominio,
                NumeroDocumento = t.Identificacion,
                Porcentaje = t.ParticipacionCuota
            }).ToList() ?? new List<TitularModel>(),
            RegimenPropiedadAnalisis = dto.RegimenPropiedadAnalisis,
            TradicionActos = dto.TradicionActos?.Select(t => new TradicionActoModel
            {
                Anio = t.Anio,
                NumeroAnotacion = t.NumeroAnotacion,
                Fecha = t.Fecha,
                CodigoSnr = t.CodigoSnr,
                ActoJuridico = t.ActoJuridico,
                CadenaDeDominio = t.CadenaDeDominio,
                AnalisisJuridico = t.AnalisisJuridico,
                AnalisisImpacto = t.AnalisisImpacto
            }).ToList() ?? new List<TradicionActoModel>(),
            CertificacionTracto = dto.CertificacionTracto,
            DiagnosticoEjecutivo = dto.DiagnosticoEjecutivo,
            DocumentosAnalizados = dto.DocumentosAnalizados?.ToList() ?? new List<string>()
        };
    }

    public static AnalisisResultadoJsonDto ToDto(this DiagnosticoPredialModel model)
    {
        if (model is null) return new AnalisisResultadoJsonDto();

        return new AnalisisResultadoJsonDto
        {
            MatriculaFMI = model.MatriculaFMI,
            ORIP = model.ORIP,
            Departamento = model.Departamento,
            Municipio = model.Municipio,
            Vereda = model.Vereda,
            NombrePredio = model.NombrePredio,
            AreaRegistrada = model.AreaRegistrada,
            PropietarioActual = model.PropietarioActual,
            EstadoFolio = model.EstadoFolio,
            Viabilidad = model.Viabilidad.ToString(),
            ResumenEjecutivo = model.ResumenEjecutivo,
            Anotaciones = model.Anotaciones?.Select(a => new AnotacionDto
            {
                NumeroAnotacion = a.Numero,
                Fecha = a.Fecha,
                Especificacion = a.Tipo,
                NaturalezaJuridica = a.Descripcion,
                CodigoSnr = a.CodigoSnr,
                HechoRegistral = a.HechoRegistral,
                AnalisisJuridico = a.AnalisisJuridico,
                EsGravamen = a.EsGravamen,
                EsMedidaCautelar = a.EsMedidaCautelar
            }).ToList() ?? new List<AnotacionDto>(),
            AlertasJuridicas = model.AlertasJuridicas?.Select(a => new AlertaJuridicaDto
            {
                Titulo = a.Titulo,
                NivelRiesgo = a.NivelRiesgo,
                Descripcion = a.Descripcion,
                Recomendacion = a.Recomendacion
            }).ToList() ?? new List<AlertaJuridicaDto>(),
            Observaciones = model.Observaciones?.ToList() ?? new List<string>(),
            ObservacionAmbiental = model.ObservacionAmbiental,
            ExclusionResponsabilidad = model.ExclusionResponsabilidad,
            NumeroEscritura = model.NumeroEscritura,
            Notaria = model.Notaria,
            CiudadNotaria = model.CiudadNotaria,
            FechaEscritura = model.FechaEscritura,
            Otorgantes = model.Otorgantes?.ToList() ?? new List<string>(),
            Cuantia = model.Cuantia,
            Linderos = model.Linderos,
            CedulaCatastral = model.CedulaCatastral,
            Nupre = model.Nupre,
            FolioMatriz = model.FolioMatriz,
            FoliosDerivados = model.FoliosDerivados,
            FechaExpedicionCertificado = model.FechaExpedicionCertificado,
            OrigenCabidaActual = model.OrigenCabidaActual,
            ConclusionPredial = model.ConclusionPredial,
            AreaSegunFmi = model.AreaSegunFmi,
            AreaAdjudicacionInicial = model.AreaAdjudicacionInicial,
            DesenglobesVentasParciales = model.DesenglobesVentasParciales,
            AreaRemanenteReal = model.AreaRemanenteReal,
            LinderosDescripcion = model.LinderosDescripcion,
            SoporteDocumentalLinderos = model.SoporteDocumentalLinderos,
            Titulares = model.Titulares?.Select(t => new TitularDto
            {
                Nombre = t.Nombre,
                CondicionDominio = t.TipoDocumento,
                Identificacion = t.NumeroDocumento,
                ParticipacionCuota = t.Porcentaje
            }).ToList() ?? new List<TitularDto>(),
            RegimenPropiedadAnalisis = model.RegimenPropiedadAnalisis,
            TradicionActos = model.TradicionActos?.Select(t => new TradicionActoDto
            {
                Anio = t.Anio,
                NumeroAnotacion = !string.IsNullOrWhiteSpace(t.NumeroAnotacion) ? t.NumeroAnotacion : t.NumeroEscritura,
                Fecha = t.Fecha,
                CodigoSnr = t.CodigoSnr,
                ActoJuridico = !string.IsNullOrWhiteSpace(t.ActoJuridico) ? t.ActoJuridico : t.Otorgante,
                CadenaDeDominio = !string.IsNullOrWhiteSpace(t.CadenaDeDominio) ? t.CadenaDeDominio : t.Adquirente,
                AnalisisJuridico = t.AnalisisJuridico,
                AnalisisImpacto = t.AnalisisImpacto
            }).ToList() ?? new List<TradicionActoDto>(),
            CertificacionTracto = model.CertificacionTracto,
            DiagnosticoEjecutivo = model.DiagnosticoEjecutivo,
            DocumentosAnalizados = model.DocumentosAnalizados?.ToList() ?? new List<string>()
        };
    }

    private static EstadoViabilidad MapearViabilidad(string viabilidad)
    {
        if (string.IsNullOrWhiteSpace(viabilidad))
            return EstadoViabilidad.RequiereRevision;

        if (Enum.TryParse<EstadoViabilidad>(viabilidad.Trim(), ignoreCase: true, out var estadoDirecto))
            return estadoDirecto;

        var normalized = viabilidad.Trim().ToLowerInvariant();

        return normalized switch
        {
            "viable" => EstadoViabilidad.Viable,
            "no viable" or "alerta critica" or "alertacritica" or "alertacrítica" or "critica" or "crítica" => EstadoViabilidad.AlertaCritica,
            _ => EstadoViabilidad.RequiereRevision
        };
    }
}
