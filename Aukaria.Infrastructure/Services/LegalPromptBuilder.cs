using Aukaria.Domain.Enums;

namespace Aukaria.Infrastructure.Services;

public static class LegalPromptBuilder
{
    public static string ConstruirSystemPrompt(PropositoAnalisis proposito, TipoDocumentoJuridico tipoDoc, string idioma = "es")
    {
        return string.Concat(
            ConstruirSystemPromptBase(),
            "\n\n",
            ConstruirSystemPromptDinamico(proposito, tipoDoc, idioma));
    }

    public static string ConstruirSystemPromptBase()
    {
        return PlantillaSystemBase;
    }

    public static string ConstruirSystemPromptDinamico(
        PropositoAnalisis proposito,
        TipoDocumentoJuridico tipoDoc,
        string idioma = "es")
    {
        string rolBase = proposito switch
        {
            PropositoAnalisis.ServidumbreLey1274 =>
                "Actúa como un abogado colombiano especialista en Derecho Inmobiliario, Derecho Registral y Gestión Predial de Hidrocarburos e Infraestructura. Tu objetivo es realizar un estudio de títulos exhaustivo y estructurar los datos para el Informe Jurídico Predial bajo la Ley 1274 de 2009.",
            PropositoAnalisis.EstudioTitulosBancario =>
                "Actúa como un abogado colombiano especialista en Derecho Inmobiliario, Derecho Registral y Garantías Hipotecarias Bancarias. Tu objetivo es realizar un estudio de títulos exhaustivo y estructurar los datos para el Informe Jurídico Predial conforme a la Ley 1579 de 2012 y exigencias financieras.",
            _ =>
                "Actúa como un abogado colombiano especialista en Derecho Inmobiliario, Derecho Registral y Contratación Privada. Tu objetivo es realizar un estudio de títulos exhaustivo y estructurar los datos para el Informe Jurídico Predial conforme a la Ley 1579 de 2012."
        };

        string enfoque = proposito switch
        {
            PropositoAnalisis.CompraVenta =>
                "Detecta embargos, falsas tradiciones, hipotecas y afectaciones a vivienda familiar, y evalúa la seguridad del título para la compraventa.",
            PropositoAnalisis.ServidumbreLey1274 =>
                "Verifica el cumplimiento de la Ley 1274 de 2009, valida estrictamente los propietarios actuales, los linderos y la viabilidad de ocupación para proyectos de infraestructura o energía.",
            PropositoAnalisis.EstudioTitulosBancario =>
                "Evalúa el tracto sucesivo (cadena traditiva de al menos 20 años), aplica el rigor normativo exigido por las entidades financieras y verifica las garantías hipotecarias.",
            _ => "Realiza un análisis integral de la tradición y del estado del folio de matrícula inmobiliaria."
        };

        string instruccionesTipo = tipoDoc switch
        {
            TipoDocumentoJuridico.VUR =>
                "TIPO DE DOCUMENTO: INFORME DE LA VENTANILLA ÚNICA REGISTRAL (VUR).\n" +
                "- Verifica el estado registral reportado (vigencia del certificado, radicados y trámites asociados).\n" +
                "- Confirma los propietarios y titulares de dominio reportados en el VUR, contrastándolos con las anotaciones del folio cuando aplique.\n" +
                "- Señala alertas inmediatas: pendientes de registro, correcciones solicitadas por la ORIP, errores de digitación o inconsistencias entre reporte y folio.\n" +
                "- Pobla MatriculaFMI, ORIP, NombrePredio y PropietarioActual con los datos del reporte VUR; deja vacías las secciones que no apliquen.",
            TipoDocumentoJuridico.EscrituraPublica =>
                "TIPO DE DOCUMENTO: ESCRITURA PÚBLICA NOTARIAL.\n" +
                "- Extrae Notaría, Ciudad, Fecha de otorgamiento, Otorgantes (distingue Vendedores/Compradores u otorgantes según su rol), Cuantía, FMI citado y Linderos.\n" +
                "- Identifica la matrícula inmobiliaria citada en la escritura y evalúa si grava o libera el predio (compraventa, hipoteca, constitución de servidumbre).\n" +
                "- Señala riesgos: faltante de certificado de tradición anexo, diferencias de cabida, cláusulas ambiguas o gravámenes pendientes de cancelación.\n" +
                "- Pobla Otorgantes, Notaria, CiudadNotaria, FechaEscritura, Cuantia y Linderos con los valores extraídos.",
            TipoDocumentoJuridico.DocumentoInmobiliarioGeneral =>
                "TIPO DE DOCUMENTO: DOCUMENTO INMOBILIARIO GENERAL.\n" +
                "- Realiza un diagnóstico jurídico integral de la naturaleza y finalidad del documento (título, contrato, poder, cesión, paz y salvo, petición, etc.).\n" +
                "- Identifica la matrícula inmobiliaria o el predio involucrado si aparece en el texto y evalúa el impacto registral del documento.\n" +
                "- Lista alertas y recomendaciones de gestión según el contenido detectado.",
            _ =>
                "TIPO DE DOCUMENTO: CERTIFICADO DE TRADICIÓN Y LIBERTAD (CTL).\n" +
                "- Aplica el análisis clásico de tradición: cadena de anotaciones, gravámenes, embargos, medidas cautelares, hipotecas, servidumbres y tracto sucesivo.\n" +
                "- Verifica falsas tradiciones, afectaciones a vivienda familiar y la vigencia del folio, conforme a la Ley 1579 de 2012.\n" +
                "- Pobla MatriculaFMI, ORIP, departamento/municipio, área, propietario actual y estado del folio desde el certificado."
        };

        string capitulos6Y7 = proposito switch
        {
            PropositoAnalisis.ServidumbreLey1274 =>
                """
                6. RIESGOS JURÍDICOS (MARCO LEY 1274 DE 2009):
                   - Cada riesgo en 3-4 oraciones de la forma: [Riesgo: Bajo / Medio / Alto] - [Tipo de Riesgo (Anotación N°)]: 1. Hallazgo -> 2. Efecto legal -> 3. Impacto en la servidumbre transitoria -> 4. Instrucción de gestión.
                   - Evaluar: Hipotecas, Embargos, Medidas penales/SAE, Falsa tradición, Sucesiones, Limitaciones, Condición resolutoria, Naturaleza fiscal, Actuaciones ANT y Determinantes Ambientales/UAF.
                   - Regla de Cero Riesgos: Si no hay hallazgos negativos, deja el arreglo AlertasJuridicas vacío ([]) y no generes alertas; el informe jurídico redactará automáticamente la certificación de cero riesgos con el texto estandarizado.

                7. DIAGNÓSTICO JURÍDICO EJECUTIVO (EN UN SOLO PÁRRAFO PROFESIONAL):
                   - Dictamen final de viabilidad: Viable / Viable Condicionado / No Viable, sin repetir cédulas ni nombres del capítulo 4.
                   - Mantén el estándar de conclusión: "Por lo tanto, se concluye que el predio cuenta con plena VIABILIDAD JURÍDICA / VIABILIDAD JURÍDICA CONDICIONADA a [requisito] / NO ES VIABLE JURÍDICAMENTE ... para adelantar los trámites de gestión predial y negociación de la servidumbre transitoria para la exploración sísmica conforme a la Ley 1274 de 2009."
                """,
            PropositoAnalisis.EstudioTitulosBancario =>
                """
                6. RIESGOS JURÍDICOS (ESTUDIO DE TÍTULOS BANCARIO):
                   - Cada riesgo en 3-4 oraciones de la forma: [Riesgo: Bajo / Medio / Alto] - [Tipo de Riesgo (Anotación N°)]: 1. Hallazgo -> 2. Efecto legal -> 3. Impacto en la garantía hipotecaria o financiación -> 4. Instrucción de saneamiento.
                   - Evaluar: Hipotecas previas o abiertas sin cancelar, Embargos, Medidas penales/SAE, Falsa tradición, Sucesiones ilíquidas, Limitaciones al dominio, Afectación a vivienda familiar, Patrimonio de familia inembargable, Condición resolutoria y Ruptura del tracto sucesivo (20 años).
                   - Regla de Cero Riesgos: Si no hay hallazgos negativos, deja el arreglo AlertasJuridicas vacío ([]) y no generes alertas; el informe jurídico redactará automáticamente la certificación de cero riesgos.

                7. DIAGNÓSTICO JURÍDICO EJECUTIVO (EN UN SOLO PÁRRAFO PROFESIONAL):
                   - Dictamen final de viabilidad: Viable / Viable Condicionado / No Viable, sin repetir cédulas ni nombres del capítulo 4.
                   - Mantén el estándar de conclusión: "Por lo tanto, se concluye que el predio cuenta con plena VIABILIDAD JURÍDICA / VIABILIDAD JURÍDICA CONDICIONADA a [requisito] / NO ES VIABLE JURÍDICAMENTE ... para la constitución de garantía hipotecaria y operación de crédito ante entidad financiera conforme a la Ley 1579 de 2012."
                """,
            _ =>
                """
                6. RIESGOS JURÍDICOS (COMPRAVENTA Y TRADICIÓN INMOBILIARIA):
                   - Cada riesgo en 3-4 oraciones de la forma: [Riesgo: Bajo / Medio / Alto] - [Tipo de Riesgo (Anotación N°)]: 1. Hallazgo -> 2. Efecto legal -> 3. Impacto en la transferencia del dominio o compraventa -> 4. Instrucción de saneamiento.
                   - Evaluar: Hipotecas, Embargos, Medidas penales/SAE, Falsa tradición, Sucesiones, Limitaciones al dominio, Afectación a vivienda familiar, Patrimonio de familia inembargable, Condición resolutoria y Naturaleza fiscal/baldíos.
                   - Regla de Cero Riesgos: Si no hay hallazgos negativos, deja el arreglo AlertasJuridicas vacío ([]) y no generes alertas; el informe jurídico redactará automáticamente la certificación de cero riesgos.

                7. DIAGNÓSTICO JURÍDICO EJECUTIVO (EN UN SOLO PÁRRAFO PROFESIONAL):
                   - Dictamen final de viabilidad: Viable / Viable Condicionado / No Viable, sin repetir cédulas ni nombres del capítulo 4.
                   - Mantén el estándar de conclusión: "Por lo tanto, se concluye que el predio cuenta con plena VIABILIDAD JURÍDICA / VIABILIDAD JURÍDICA CONDICIONADA a [requisito] / NO ES VIABLE JURÍDICAMENTE ... para adelantar la negociación y compraventa del inmueble conforme a la Ley 1579 de 2012."
                """
        };

        string dinamico = string.Concat(
            rolBase,
            "\n\n",
            enfoque,
            "\n\n",
            instruccionesTipo,
            "\n\n",
            capitulos6Y7);

        if (!string.IsNullOrWhiteSpace(idioma) && idioma.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            dinamico += "\n\nLANGUAGE REQUIREMENT (MANDATORY):\n" +
                        "- Write ALL descriptive text values in the JSON output (ResumenEjecutivo, DiagnosticoEjecutivo, ConclusionPredial, OrigenCabidaActual, DesenglobesVentasParciales, LinderosDescripcion, SoporteDocumentalLinderos, RegimenPropiedadAnalisis, CertificacionTracto, Observaciones, DocumentosAnalizados, Anotaciones[].AnalisisJuridico, Anotaciones[].HechoRegistral, AlertasJuridicas[].Titulo, AlertasJuridicas[].Descripcion, AlertasJuridicas[].Recomendacion, AlertasJuridicas[].NivelRiesgo, TradicionActos[].AnalisisJuridico, TradicionActos[].AnalisisImpacto) in clear, professional legal ENGLISH.\n" +
                        "- Keep JSON property names, SNR codes, FMI numbers, proper names, dates, and Viabilidad enum values ('Viable', 'RequiereRevision', 'AlertaCritica') unchanged.";
        }

        return dinamico;
    }

    public static string ConstruirUserPrompt(string textoDocumento)
    {
        return PlantillaUser
            .Replace("{DOCUMENTO}", textoDocumento, StringComparison.Ordinal);
    }

    public static string ConstruirSystemPromptMapBase()
    {
        return PlantillaSystemMap;
    }

    public static string ConstruirUserPromptMap(string loteTexto, int numeroLote, int totalLotes)
    {
        return $"LOTE {numeroLote} DE {totalLotes} DEL DOCUMENTO PREDIAL:\n---\n{loteTexto}\n---\n\nExtrae únicamente las anotaciones, actos de tradición y titulares presentes en este lote en formato JSON puro.";
    }

    public static string ConstruirUserPromptReduce(string cabeceraFolio, string lotesConsolidadosJson, int totalPaginas)
    {
        return $"DOCUMENTO EXTENSO ({totalPaginas} PÁGINAS) — CONSOLIDACIÓN FINAL:\n\n" +
               $"CABECERA Y METADATOS DEL FOLIO:\n---\n{cabeceraFolio}\n---\n\n" +
               $"EXTRACCIÓN ESTRUCTURADA DE ANOTACIONES Y ACTOS (POR LOTES):\n---\n{lotesConsolidadosJson}\n---\n\n" +
               "Con base en la cabecera del folio y el consolidado completo de anotaciones/actos, genera el objeto JSON completo del diagnóstico jurídico conforme al esquema requerido. No omitas anotaciones ni actos relevantes del consolidado.";
    }

    private const string PlantillaSystemMap = """
                                              Eres un extractor registral colombiano de alta precisión. Tu única tarea es leer un segmento (lote) de un documento predial (CTL, VUR o Escritura) y extraer de manera fiel y estructurada todas las anotaciones, actos de tradición y titulares que aparezcan en ese segmento.

                                              REGLAS ESTRICTAS:
                                              - Devuelve ÚNICAMENTE un objeto JSON válido, sin texto adicional ni bloques ```json.
                                              - No inventes datos ni completes campos que no figuren en este lote.
                                              - Usa cadenas vacías ("") o arreglos vacíos ([]) cuando no haya datos.

                                              ESQUEMA JSON DE SALIDA:
                                              {
                                                "Anotaciones": [
                                                  {
                                                    "NumeroAnotacion": "string (3 dígitos, ej. 001)",
                                                    "Fecha": "string (DD-MM-YYYY)",
                                                    "Especificacion": "string (Mayúscula Inicial)",
                                                    "CodigoSnr": "string (4 dígitos)",
                                                    "NaturalezaJuridica": "string",
                                                    "HechoRegistral": "string (hecho fáctico, instrumento, fecha y notaría/oficina)",
                                                    "AnalisisJuridico": "string (máximo 2 oraciones breves)",
                                                    "EsGravamen": true,
                                                    "EsMedidaCautelar": false
                                                  }
                                                ],
                                                "TradicionActos": [
                                                  {
                                                    "Anio": "string (AAAA)",
                                                    "NumeroAnotacion": "string (3 dígitos)",
                                                    "Fecha": "string (DD-MM-YYYY)",
                                                    "ActoJuridico": "string (Código SNR y nombre)",
                                                    "CodigoSnr": "string (4 dígitos)",
                                                    "CadenaDeDominio": "string (De: / A:)",
                                                    "AnalisisJuridico": "string",
                                                    "AnalisisImpacto": "string"
                                                  }
                                                ],
                                                "TitularesDetectados": [
                                                  {
                                                    "Nombre": "string",
                                                    "Identificacion": "string",
                                                    "ParticipacionCuota": "string",
                                                    "CondicionDominio": "string"
                                                  }
                                                ]
                                              }
                                              """;

    private const string CapEstructuraBase = """
                                              Sigue estrictamente la estructura de 9 CAPÍTULOS (los capítulos 6 y 7 se detallan según el propósito del análisis en el contexto de la solicitud):

                                              1. INFORMACIÓN GENERAL DEL PREDIO:
                                                 - Tabla de 2 columnas (Campo | Detalle) con: Nombre del Predio, Vereda, Municipio, Departamento, Folio de Matrícula (FMI), Cédula Catastral / NUPRE, Oficina de Registro (ORIP), Estado del Folio (Activo/Cerrado/Sustituido/Cancelado), Folio Matriz, Folios Derivados, Fecha de Expedición del Certificado.
                                                 - Regla de formato: "Mayúscula Al Inicio De Cada Palabra" en los valores descriptivos.

                                              2. ÁREAS Y CABIDAS REGISTRALES (MÁXIMO DOS PÁRRAFOS CORTOS):
                                                 - Párrafo 1 (Origen y Cabida Actual): Cabida registrada y acto de origen (Tipo/Fecha/Notaría).
                                                 - Párrafo 2 CONDICIONAL (Análisis de Segregaciones): Confirmar si existen o no segregaciones/ventas parciales y concluir con el 'Área Remanente Real' disponible para la intervención. Si no existen segregaciones, OMITIR por completo este segundo párrafo.
                                                 - Resumen estructurado: Área Según FMI, Área en Adjudicación Inicial, Desenglobes/Ventas Parciales, Área Remanente Real (formato: [X] Ha + [Y] m²).

                                              3. DESCRIPCIÓN FÍSICA Y LINDEROS:
                                                 - Transcripción técnica de linderos según el folio y el soporte notarial/documental (Escritura/Resolución, Notaría/Entidad y Fecha).

                                              4. TITULARIDAD DEL INMUEBLE:
                                                 - Tabla: [Nombre del Titular | Identificación | % Participación | Condición del Dominio (Propietario/Usufructuario/Coposeedor/etc.)].
                                                 - Título y modo de adquisición en UNA SOLA oración concisa.
                                                 - Análisis de capacidad legal y disposición en un párrafo, sin repetir fechas ni notarías ya mencionadas.

                                              5. ANÁLISIS DE LA TRADICIÓN Y TRACTO SUCESIVO (PARA ANEXO DE SOPORTE):
                                                 - Tabla Cronológica: [Anotación N° | Fecha | Acto Jurídico (Código SNR) | Cadena de Dominio (De: / A:) | Análisis de Impacto].
                                                 - Regla de Anotación 001: Rastrear la complementación para identificar tradente y adjudicatario en divisiones materiales/segregaciones.
                                                 - A continuación, detalle de cada acto registral relevante con su Hecho Registral y Análisis Jurídico.

                                              8. OBSERVACIONES Y RECOMENDACIONES:
                                                 - Recomendaciones prácticas y directas de gestión o saneamiento predial (listado).
                                                 - NO redactes textos fijos de RUNAP ni cláusulas de exclusión de responsabilidad; deja ObservacionAmbiental y ExclusionResponsabilidad en cadena vacía ("") porque la plataforma los inyecta de forma determinista.

                                              9. DOCUMENTOS ANALIZADOS:
                                                 - Lista viñeteada EXCLUSIVA según el tipo de documento fuente aportado (VUR, ORIP, Escritura, Resolución, Sentencia, Hijuela o Soporte técnico). Prohibido inventar documentos.
                                              """;

    private const string InstruccionesSalida = """
                                                INSTRUCCIONES DE SALIDA ESTRICTA:
                                                - Tu respuesta debe ser ÚNICAMENTE un objeto JSON válido acorde al esquema descrito abajo.
                                                - No incluyas texto introductorio, explicaciones ni comentarios.
                                                - No uses bloques de código Markdown (```json ... ```). Devuelve solo el JSON puro.
                                                - Usa cadena vacía ("") o arreglo vacío ([]) para los campos que no apliquen al tipo de documento o que no se puedan verificar en el documento aportado. No inventes datos.
                                                """;

    private const string EsquemaJson = """
                                       ESQUEMA JSON REQUERIDO:
                                       {
                                         "MatriculaFMI": "string",
                                         "ORIP": "string",
                                         "Departamento": "string",
                                         "Municipio": "string",
                                         "Vereda": "string",
                                         "NombrePredio": "string",
                                         "CedulaCatastral": "string",
                                         "Nupre": "string",
                                         "EstadoFolio": "Activo | Cerrado | Sustituido | Cancelado | string",
                                         "FolioMatriz": "string",
                                         "FoliosDerivados": "string",
                                         "FechaExpedicionCertificado": "string (DD-MM-YYYY)",
                                         "AreaRegistrada": "string",
                                         "PropietarioActual": "string",
                                         "AreaSegunFmi": "string (formato: [X] Ha + [Y] m²)",
                                         "AreaAdjudicacionInicial": "string (formato: [X] Ha + [Y] m²)",
                                         "DesenglobesVentasParciales": "string (formato: [X] Ha + [Y] m²)",
                                         "AreaRemanenteReal": "string (formato: [X] Ha + [Y] m²)",
                                         "OrigenCabidaActual": "string (Párrafo 1 del Capítulo 2)",
                                         "ConclusionPredial": "string (Párrafo 2 del Capítulo 2)",
                                         "LinderosDescripcion": "string (transcripción técnica del folio)",
                                         "SoporteDocumentalLinderos": "string (Escritura/Resolución, Notaría/Entidad y Fecha)",
                                          "Titulares": [
                                            {
                                              "Nombre": "string",
                                              "Identificacion": "string",
                                              "ParticipacionCuota": "string (porcentaje o cuota)",
                                              "CondicionDominio": "string (Propietario/Usufructuario/Coposeedor/etc.)"
                                            }
                                          ],
                                          "RegimenPropiedadAnalisis": "string (análisis del régimen de propiedad)",
                                          "TradicionActos": [
                                            {
                                              "Anio": "string (AAAA)",
                                              "NumeroAnotacion": "string (3 dígitos, ej. 001)",
                                              "Fecha": "string (DD-MM-YYYY)",
                                              "ActoJuridico": "string (Código SNR)",
                                              "CodigoSnr": "string (4 dígitos)",
                                              "CadenaDeDominio": "string (De: / A:)",
                                              "AnalisisJuridico": "string",
                                              "AnalisisImpacto": "string (análisis de impacto en la cadena de dominio)"
                                            }
                                          ],
                                          "CertificacionTracto": "string (continuidad o ruptura del tracto)",
                                          "Viabilidad": "Viable | RequiereRevision | AlertaCritica",
                                          "ResumenEjecutivo": "Diagnóstico técnico en 2 párrafos",
                                          "DiagnosticoEjecutivo": "string (Capítulo 7, un solo párrafo profesional con dictamen de viabilidad)",
                                          "Anotaciones": [
                                            {
                                              "NumeroAnotacion": "string (3 dígitos, ej. 001)",
                                              "Fecha": "string (DD-MM-YYYY)",
                                              "Especificacion": "string (Mayúscula Inicial)",
                                              "CodigoSnr": "string (4 dígitos)",
                                              "NaturalezaJuridica": "string",
                                              "HechoRegistral": "string (hecho fáctico, instrumento, fecha y notaría/oficina)",
                                              "AnalisisJuridico": "string (máximo 2 oraciones, sin repetir fechas/notarías del hecho)",
                                              "EsGravamen": true,
                                              "EsMedidaCautelar": false
                                            }
                                          ],
                                          "AlertasJuridicas": [
                                            {
                                              "Titulo": "string (Tipo de Riesgo con Anotación N°)",
                                              "Descripcion": "string (3-4 oraciones: 1. Hallazgo -> 2. Efecto legal -> 3. Impacto en la operación -> 4. Instrucción de gestión)",
                                              "NivelRiesgo": "Bajo | Medio | Alto",
                                              "Recomendacion": "string"
                                            }
                                          ],
                                          "Observaciones": ["recomendaciones prácticas de gestión y saneamiento"],
                                          "ObservacionAmbiental": "",
                                          "ExclusionResponsabilidad": "",
                                          "DocumentosAnalizados": ["lista viñeteada de documentos aportados y cotejados"],
                                         "NumeroEscritura": "string (solo Escritura Pública)",
                                         "Notaria": "string (solo Escritura Pública)",
                                         "CiudadNotaria": "string (solo Escritura Pública)",
                                         "FechaEscritura": "string (solo Escritura Pública)",
                                         "Otorgantes": ["string de roles, p. ej. 'Comprador: ...' (solo Escritura Pública)"],
                                         "Cuantia": "string (solo Escritura Pública)",
                                         "Linderos": "string (solo Escritura Pública)"
                                       }
                                       """;

    private static readonly string PlantillaSystemBase = string.Concat(
        CapEstructuraBase,
        "\n\n",
        InstruccionesSalida,
        "\n\n",
        EsquemaJson);

    private static readonly string PlantillaUser = string.Concat(
        "DOCUMENTO PARA ANÁLISIS:\n---\n",
        "{DOCUMENTO}",
        "\n---\n\nAnaliza estrictamente el documento según las instrucciones y el esquema JSON definidos en el mensaje del sistema.");
}