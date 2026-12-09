import { Suspense, lazy, useEffect, useRef, useState } from "react"
import { AnimatePresence, motion } from "framer-motion"
import Navbar from "./components/Navbar"
import MainAppView from "./components/MainAppView"
import LoginModal from "./components/LoginModal"
import ProcessingOverlay from "./components/ProcessingOverlay"
import FloatingAnalysisTracker from "./components/FloatingAnalysisTracker"
import CompletionToast from "./components/CompletionToast"
import TopographyBackground from "./components/TopographyBackground"
import { useLanguage, useT } from "./i18n/LanguageContext"
import {
  descargarReporteWord,
  descargarAnexoTractoWord,
  iniciarAnalisisJob,
  suscribirProgresoJob,
  obtenerUsuarioActual,
  obtenerAnalisisPorId,
  enviarReporteWord,
  cerrarSesion,
  obtenerHistorial,
  guardarToken,
  obtenerToken,
} from "./services/apiService"

const ACTIVE_JOB_KEY = "aukaria_active_job_id"
const ACTIVE_JOB_BG_KEY = "aukaria_active_job_bg"

const LandingPage = lazy(() => import("./components/LandingPage"))

const fade = { duration: 0.3 }
const spring = { type: "spring", stiffness: 400, damping: 30 }

function extraerInfoPredio(res) {
  const r = res?.Resultado ?? res?.resultado ?? {}
  const info = r?.informacionGeneral || r?.capitulo1 || r
  const v = (obj, ...keys) => {
    for (const k of keys) {
      const val = obj?.[k]
      if (val !== undefined && val !== null && String(val).trim() !== "") return String(val).trim()
    }
    return ""
  }
  return {
    matricula:
      v(info, "MatriculaFMI", "matriculaFMI", "FolioMatricula", "folioMatricula", "matricula") ||
      v(r, "MatriculaFMI", "matriculaFMI", "FolioMatricula", "folioMatricula", "matricula") ||
      v(res, "MatriculaFMI", "matriculaFMI"),
    nombrePredio:
      v(info, "NombrePredio", "nombrePredio") ||
      v(r, "NombrePredio", "nombrePredio") ||
      v(res, "NombrePredio", "nombrePredio"),
    municipio:
      v(info, "Municipio", "municipio") || v(r, "Municipio", "municipio") || v(res, "Municipio", "municipio"),
    departamento:
      v(info, "Departamento", "departamento") ||
      v(r, "Departamento", "departamento") ||
      v(res, "Departamento", "departamento"),
    orip:
      v(info, "ORIP", "orip", "oficinaRegistro", "OficinaRegistro") ||
      v(r, "ORIP", "orip", "oficinaRegistro", "OficinaRegistro") ||
      v(res, "ORIP", "orip", "oficinaRegistro", "OficinaRegistro"),
    cedulaCatastral:
      v(info, "CedulaCatastral", "cedulaCatastral") ||
      v(r, "CedulaCatastral", "cedulaCatastral") ||
      v(res, "CedulaCatastral", "cedulaCatastral"),
  }
}

function ErrorBanner({ message, onClose, tipo = "error" }) {
  const t = useT()
  const exito = tipo === "exito"
  return (
    <motion.div
      role="alert"
      initial={{ opacity: 0, y: 16 }}
      animate={{ opacity: 1, y: 0 }}
      exit={{ opacity: 0, y: 8 }}
      transition={spring}
      className="fixed bottom-5 left-1/2 z-[60] w-[calc(100%-2rem)] max-w-md -translate-x-1/2"
    >
      <div
        className={`flex items-start gap-3 rounded-2xl border p-4 shadow-2xl backdrop-blur-2xl ${
          exito ? "border-emerald-200 bg-emerald-50/80" : "border-red-200 bg-red-50/80"
        }`}
      >
        <svg
          viewBox="0 0 24 24"
          className={`mt-0.5 h-4 w-4 shrink-0 ${exito ? "text-emerald-600" : "text-red-600"}`}
          fill="none"
          stroke="currentColor"
          strokeWidth={2}
        >
          <circle cx="12" cy="12" r="9" />
          {exito ? (
            <path d="m8 12 3 3 5-6" strokeLinecap="round" strokeLinejoin="round" />
          ) : (
            <path d="M12 8v4M12 16h.01" strokeLinecap="round" />
          )}
        </svg>
        <div className="min-w-0 flex-1">
          <p className={`text-xs font-bold ${exito ? "text-emerald-700" : "text-red-600"}`}>
            {exito ? t("common.done") : t("common.errorTitle")}
          </p>
          <p className={`mt-0.5 text-xs leading-relaxed ${exito ? "text-emerald-800/80" : "text-red-700/80"}`}>{message}</p>
        </div>
        <button
          type="button"
          onClick={onClose}
          aria-label="Cerrar notificación"
          className={`shrink-0 rounded-full p-1 transition-colors duration-150 ${
            exito
              ? "text-emerald-500 hover:bg-emerald-100 hover:text-emerald-700"
              : "text-red-400 hover:bg-red-100 hover:text-red-600"
          }`}
        >
          <svg
            viewBox="0 0 24 24"
            className="h-3.5 w-3.5"
            fill="none"
            stroke="currentColor"
            strokeWidth={2}
          >
            <path d="M18 6 6 18M6 6l12 12" strokeLinecap="round" />
          </svg>
        </button>
      </div>
    </motion.div>
  )
}

function normalizarUsuario(dto) {
  const rol =
    String(dto?.Rol ?? dto?.rol ?? "").toLowerCase() === "adminempresa"
      ? "Admin Legal"
      : "Analista Jurídico"
  return {
    ...dto,
    id: dto?.Id,
    empresaId: dto?.EmpresaId,
    usuarioId: dto?.Id,
    nombre: dto?.Nombre || dto?.nombre || "Analista",
    email: dto?.Email || dto?.email || "",
    empresa: dto?.EmpresaNombre || dto?.empresa || "Empresa Demo S.A.S.",
    rol,
    proveedor: dto?.Provider || dto?.provider || "local",
    creditosUsados: 1,
    creditosTotal: 50,
  }
}

const tieneTokenInicial = (() => {
  const match = window.location.search?.match(/[?&]token=([^&]+)/)
  if (match) return true
  try {
    return !!(
      localStorage.getItem("aukaria_token") ||
      localStorage.getItem("token") ||
      localStorage.getItem("authToken")
    )
  } catch {
    return false
  }
})()

function reproducirTonoCompletado() {
  try {
    const AudioCtx = window.AudioContext || window.webkitAudioContext
    if (!AudioCtx) return
    const ctx = new AudioCtx()
    const now = ctx.currentTime
    const notas = [660, 880] // Mi5 -> La5: pequeño arpegio de éxito
    notas.forEach((frec, i) => {
      const osc = ctx.createOscillator()
      const gain = ctx.createGain()
      osc.type = "sine"
      osc.frequency.value = frec
      const t = now + i * 0.18
      gain.gain.setValueAtTime(0.0001, t)
      gain.gain.exponentialRampToValueAtTime(0.18, t + 0.03)
      gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.35)
      osc.connect(gain).connect(ctx.destination)
      osc.start(t)
      osc.stop(t + 0.4)
    })
    window.setTimeout(() => ctx.close().catch(() => {}), 1200)
  } catch {
    /* ignora: el tono es opcional */
  }
}

function App() {
  const { langShort } = useLanguage()
  const [paso, setPaso] = useState(tieneTokenInicial ? "cargando" : "landing")
  const [authError, setAuthError] = useState("")
  const [usuario, setUsuario] = useState(null)
  const [isProcessing, setIsProcessing] = useState(false)
  const [resultado, setResultado] = useState(null)
  const [preAnalisisData, setPreAnalisisData] = useState(null)
  const [historial, setHistorial] = useState([])
  const [progresoAnalisis, setProgresoAnalisis] = useState(null)
  const [errorMsg, setErrorMsg] = useState("")
  const [notifTipo, setNotifTipo] = useState("error")
  const [enSegundoPlano, setEnSegundoPlano] = useState(false)
  const [notificacionLista, setNotificacionLista] = useState(null)
  const errorTimerRef = useRef(null)
  const pendienteRef = useRef(null)
  const segundoPlanoRef = useRef(false)
  const processingRef = useRef(false)
  const analysisAbortRef = useRef(null)

  useEffect(() => {
    return () => {
      analysisAbortRef.current?.abort()
    }
  }, [])

  useEffect(() => {
    const params = new URLSearchParams(window.location.search)
    const token = params.get("token")
    const errParam = params.get("authError")

    if (errParam) {
      setAuthError(errParam)
      notificar(errParam, "error")
      window.history.replaceState({}, document.title, window.location.pathname)
    }

    if (token) {
      try {
        guardarToken(token)

        const base64Url = token.split(".")[1]
        const base64 = base64Url.replace(/-/g, "+").replace(/_/g, "/")
        const jsonPayload = decodeURIComponent(
          atob(base64)
            .split("")
            .map((c) => "%" + ("00" + c.charCodeAt(0).toString(16)).slice(-2))
            .join("")
        )
        const payload = JSON.parse(jsonPayload)

        const user = {
          id: payload["http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier"] || payload.sub,
          name: payload["http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name"] || payload.name || "Usuario",
          email: payload["http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress"] || payload.email,
          empresaId: payload.EmpresaId,
        }

        localStorage.setItem("user", JSON.stringify(user))
        setUsuario(normalizarUsuario({
          Id: user.id,
          Nombre: user.name,
          Email: user.email,
          EmpresaId: user.empresaId,
        }))
        setPaso("app")
        window.history.replaceState({}, document.title, window.location.pathname)
        cargarHistorial()
        retomarJobActivo()
        return
      } catch (err) {
        console.error("Error al procesar el token de autenticación:", err)
      }
    }

    obtenerUsuarioActual().then((dto) => {
      if (dto) {
        setUsuario(normalizarUsuario(dto))
        setPaso("app")
        cargarHistorial()
        retomarJobActivo()
      } else {
        setPaso("landing")
      }
    })
  }, [])

  const cargarHistorial = async () => {
    try {
      const data = await obtenerHistorial()
      if (Array.isArray(data)) {
        setHistorial(data)
      }
    } catch (err) {
      console.error("Error al cargar historial:", err)
    }
  }

  const notificar = (message, tipo = "error") => {
    setNotifTipo(tipo)
    setErrorMsg(message)
    window.clearTimeout(errorTimerRef.current)
    errorTimerRef.current = window.setTimeout(() => setErrorMsg(""), 6000)
  }

  const limpiarJobSession = () => {
    try {
      sessionStorage.removeItem(ACTIVE_JOB_KEY)
      sessionStorage.removeItem(ACTIVE_JOB_BG_KEY)
    } catch {
      /* ignore */
    }
  }

  const finalizarAnalisisExitoso = (res, meta = null) => {
    limpiarJobSession()
    setProgresoAnalisis(null)
    setResultado(res)
    if (res?.ResumenDeduplicacion) {
      notificar(res.ResumenDeduplicacion, res.CoherenciaVerificada === false ? "error" : "exito")
    }
    const info = extraerInfoPredio(res)
    setPreAnalisisData((prev) => ({
      ...(prev || {}),
      matricula: info.matricula || meta?.preAnalisis?.fmi || prev?.matricula || "",
      nombrePredio: info.nombrePredio || meta?.preAnalisis?.nombrePredio || prev?.nombrePredio || "",
      municipio: info.municipio || meta?.preAnalisis?.municipio || prev?.municipio || "",
      departamento: info.departamento || prev?.departamento || "",
      orip: info.orip || meta?.preAnalisis?.orip || prev?.orip || "",
      cedulaCatastral: info.cedulaCatastral || meta?.preAnalisis?.cedulaCatastral || prev?.cedulaCatastral || "",
    }))
    setHistorial((prev) => [res, ...prev.filter((h) => h.Id !== res.Id)].slice(0, 6))
    setIsProcessing(false)

    const corriendoEnSegundoPlano = segundoPlanoRef.current
    segundoPlanoRef.current = false
    setEnSegundoPlano(false)

    if (corriendoEnSegundoPlano) {
      setNotificacionLista(res)
      reproducirTonoCompletado()
    } else {
      setPaso("dashboard")
    }
  }

  const seguirJob = async (jobId, meta = null, inBackground = false) => {
    analysisAbortRef.current?.abort()
    const controller = new AbortController()
    analysisAbortRef.current = controller
    processingRef.current = true

    try {
      sessionStorage.setItem(ACTIVE_JOB_KEY, jobId)
      sessionStorage.setItem(ACTIVE_JOB_BG_KEY, inBackground ? "1" : "0")
    } catch {
      /* ignore */
    }

    segundoPlanoRef.current = inBackground
    setEnSegundoPlano(inBackground)
    setIsProcessing(true)
    setProgresoAnalisis({ Etapa: "EnCola", Porcentaje: 5, Mensaje: "En cola de procesamiento…" })

    try {
      await suscribirProgresoJob(
        jobId,
        (progreso) => setProgresoAnalisis(progreso),
        (res) => finalizarAnalisisExitoso(res, meta),
        (err) => {
          limpiarJobSession()
          setProgresoAnalisis(null)
          setIsProcessing(false)
          segundoPlanoRef.current = false
          setEnSegundoPlano(false)
          if (err?.name !== "AbortError") {
            notificar(err?.message || "Error al procesar el análisis jurídico.")
          }
        },
        controller.signal,
      )
    } finally {
      if (analysisAbortRef.current === controller) {
        analysisAbortRef.current = null
      }
      processingRef.current = false
    }
  }

  const retomarJobActivo = () => {
    try {
      const savedJobId = sessionStorage.getItem(ACTIVE_JOB_KEY)
      if (!savedJobId) return
      const savedBg = sessionStorage.getItem(ACTIVE_JOB_BG_KEY) === "1"
      seguirJob(savedJobId, null, savedBg)
    } catch {
      /* ignore */
    }
  }

  const runAnalysis = async (file, meta, inBackground = false) => {
    if (processingRef.current || isProcessing) return
    processingRef.current = true
    setErrorMsg("")
    setProgresoAnalisis({ Etapa: "EnCola", Porcentaje: 2, Mensaje: "Enviando documento a la cola…" })
    segundoPlanoRef.current = inBackground
    setEnSegundoPlano(inBackground)
    setIsProcessing(true)
    try {
      const job = await iniciarAnalisisJob(file, {
        matriculaFmi: meta?.matriculaFmi || "",
        proposito: meta?.proposito || "CompraVenta",
        tipoDocumento: meta?.tipoDocumento || "CTL",
        idioma: langShort,
      })

      if (job?.estado === "Completed" && job?.analisisPredialId) {
        const detalle = await obtenerAnalisisPorId(job.analisisPredialId)
        finalizarAnalisisExitoso(detalle, meta)
        processingRef.current = false
        return
      }

      if (!job?.jobId) {
        throw new Error("El servidor no devolvió un identificador de trabajo válido.")
      }

      await seguirJob(job.jobId, meta, inBackground)
    } catch (err) {
      limpiarJobSession()
      setProgresoAnalisis(null)
      setIsProcessing(false)
      segundoPlanoRef.current = false
      setEnSegundoPlano(false)
      processingRef.current = false
      if (err?.name !== "AbortError") {
        notificar(err.message || "Error al procesar el análisis jurídico.")
      }
    }
  }

  const handleAnalyze = (file, meta, inBackground = false) => {
    if (!usuario) {
      pendienteRef.current = { file, meta, inBackground }
      setPaso("login")
      return
    }
    runAnalysis(file, meta, inBackground)
  }

  const pasarASegundoPlano = () => {
    segundoPlanoRef.current = true
    setEnSegundoPlano(true)
    try {
      sessionStorage.setItem(ACTIVE_JOB_BG_KEY, "1")
    } catch {
      /* ignore */
    }
  }

  const volverAMaximizar = () => {
    segundoPlanoRef.current = false
    setEnSegundoPlano(false)
    try {
      sessionStorage.setItem(ACTIVE_JOB_BG_KEY, "0")
    } catch {
      /* ignore */
    }
  }

  const verDictamenEnSegundoPlano = () => {
    setNotificacionLista(null)
    setPaso("dashboard")
  }

  const handleLogin = (data) => {
    setUsuario(normalizarUsuario(data))
    const pendiente = pendienteRef.current
    pendienteRef.current = null
    if (pendiente) {
      runAnalysis(pendiente.file, pendiente.meta, pendiente.inBackground)
    } else {
      setPaso("app")
    }
  }

  const handleReabrir = async (id) => {
    const estudioLocal = historial.find((h) => h.Id === id)
    if (estudioLocal?.Resultado) {
      setResultado(estudioLocal)
      setPreAnalisisData(extraerInfoPredio(estudioLocal))
      setPaso("dashboard")
      return
    }
    try {
      const detalle = await obtenerAnalisisPorId(id)
      if (detalle) {
        setResultado(detalle)
        setPreAnalisisData(extraerInfoPredio(detalle))
        setPaso("dashboard")
      }
    } catch (err) {
      notificar(err.message || "No se pudo cargar el detalle del estudio.")
    }
  }

  const handleNuevoEstudio = () => {
    setPreAnalisisData(null)
    setPaso("app")
  }

  const handleLogout = async () => {
    analysisAbortRef.current?.abort()
    limpiarJobSession()
    try {
      await cerrarSesion()
    } catch {
      /* ignora errores al cerrar sesión */
    }
    guardarToken(null)
    localStorage.removeItem("user")
    setUsuario(null)
    setHistorial([])
    pendienteRef.current = null
    setPreAnalisisData(null)
    setIsProcessing(false)
    processingRef.current = false
    setEnSegundoPlano(false)
    segundoPlanoRef.current = false
    setNotificacionLista(null)
    setPaso("landing")
  }

  const handleDownload = async () => {
    if (!resultado) return
    try {
      await descargarReporteWord(
        resultado.Id,
        resultado.MatriculaFMI ||
          resultado.Resultado?.MatriculaFMI ||
          preAnalisisData?.matricula,
      )
    } catch (err) {
      notificar(err.message || "No se pudo descargar el reporte.")
    }
  }

  const handleDownloadAnexo = async () => {
    if (!resultado) return
    try {
      await descargarAnexoTractoWord(
        resultado.Id,
        resultado.MatriculaFMI ||
          resultado.Resultado?.MatriculaFMI ||
          preAnalisisData?.matricula,
      )
    } catch (err) {
      notificar(err.message || "No se pudo descargar el anexo de tracto sucesivo.")
    }
  }

  const handleEnviarPorCorreo = async () => {
    if (!resultado) return
    const correoUsuario = usuario?.email || usuario?.Email
    if (!correoUsuario && !obtenerToken()) {
      notificar("Debes iniciar sesión para recibir el informe por correo.")
      setPaso("login")
      return
    }
    try {
      await enviarReporteWord(resultado.Id, correoUsuario)
      notificar(
        correoUsuario
          ? `El documento fue enviado con éxito a ${correoUsuario}.`
          : "El documento fue enviado con éxito a tu correo.",
        "exito",
      )
    } catch (err) {
      notificar(err.message || "No se pudo enviar el reporte por correo.")
    }
  }

    const modo = paso === "dashboard" ? "dashboard" : "workspace"

  return (
    <div className="relative min-h-screen bg-neutral-100/80 text-neutral-900 antialiased selection:bg-[var(--brand-g1)] selection:text-white">
      <TopographyBackground />
      <AnimatePresence mode="wait">
        {paso === "cargando" && (
          <motion.div key="cargando" initial={{ opacity: 1 }} exit={{ opacity: 0 }} transition={fade} className="relative z-10 flex min-h-screen items-center justify-center">
            <div className="h-8 w-8 animate-spin rounded-full border-2 border-neutral-300 border-t-[var(--brand-g1)]" />
          </motion.div>
        )}
        {paso === "landing" && (
          <motion.div
            key="landing"
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            transition={fade}
            className="relative z-10"
          >
            <Suspense fallback={<div className="flex min-h-screen items-center justify-center"><div className="h-8 w-8 animate-spin rounded-full border-2 border-neutral-300 border-t-[var(--brand-g1)]" /></div>}>
              <LandingPage onAnalyze={handleAnalyze} onLogin={() => setPaso("login")} isProcessing={isProcessing} />
            </Suspense>
          </motion.div>
        )}
        {paso !== "cargando" && paso !== "landing" && (
          <motion.div key="app" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} transition={fade} className="relative z-10">
            <Navbar usuario={usuario} onLogout={handleLogout} />
            <main className="w-full pb-24 pt-6 md:pt-8">
              <MainAppView
                modo={modo}
                analisis={resultado}
                preAnalisisData={preAnalisisData}
                historial={historial}
                usuario={usuario}
                isProcessing={isProcessing}
                onAnalyze={runAnalysis}
                onReabrir={handleReabrir}
                onNuevoEstudio={handleNuevoEstudio}
                onDownload={handleDownload}
                onDownloadAnexo={handleDownloadAnexo}
                onEnviarPorCorreo={handleEnviarPorCorreo}
                onLogout={handleLogout}
              />
            </main>
          </motion.div>
        )}
      </AnimatePresence>

      <AnimatePresence>
        {paso === "login" && (
          <LoginModal
            initialError={authError}
            onClose={() => {
              setAuthError("")
              setPaso("landing")
            }}
            onLogin={handleLogin}
          />
        )}
      </AnimatePresence>

      <AnimatePresence>
        {isProcessing && !enSegundoPlano && (
          <ProcessingOverlay
            onComplete={() => {}}
            autoCompletar={false}
            progreso={progresoAnalisis}
            onRunInBackground={pasarASegundoPlano}
          />
        )}
      </AnimatePresence>

      <AnimatePresence>
        {isProcessing && enSegundoPlano && (
          <FloatingAnalysisTracker progreso={progresoAnalisis} onMaximize={volverAMaximizar} />
        )}
      </AnimatePresence>

      <AnimatePresence>
        {notificacionLista && (
          <CompletionToast
            fmi={
              notificacionLista.MatriculaFMI ||
              notificacionLista.Resultado?.MatriculaFMI ||
              preAnalisisData?.matricula
            }
            onVerDictamen={verDictamenEnSegundoPlano}
            onClose={() => setNotificacionLista(null)}
          />
        )}
      </AnimatePresence>

      <AnimatePresence>
        {errorMsg && <ErrorBanner message={errorMsg} tipo={notifTipo} onClose={() => setErrorMsg("")} />}
      </AnimatePresence>

    </div>
  )
}

export default App