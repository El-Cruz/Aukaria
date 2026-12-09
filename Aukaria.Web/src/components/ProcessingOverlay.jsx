import { useEffect, useRef, useState } from "react"
import { AnimatePresence, motion, useReducedMotion } from "framer-motion"
import GoogleMorphLoader from "./GoogleMorphLoader"

const spring = { type: "spring", stiffness: 320, damping: 30 }
const fade = { duration: 0.2 }

const STEP_MS = 1100
const TOTAL_MS = 3900

const ETAPA_META = {
  EnCola: {
    done: 0,
    es: "En cola de procesamiento…",
    en: "Queued for processing…",
  },
  ExtrayendoPDF: {
    done: 0,
    es: "Extrayendo texto del documento…",
    en: "Extracting text from document…",
  },
  extracting: {
    done: 0,
    es: "Extrayendo texto del documento…",
    en: "Extracting text from document…",
  },
  AnalizandoIA: {
    done: 1,
    es: "Analizando folios y gravámenes con IA…",
    en: "Analyzing folios and liens with AI…",
  },
  analyzing: {
    done: 1,
    es: "Analizando folios y gravámenes con IA…",
    en: "Analyzing folios and liens with AI…",
  },
  GuardandoResultados: {
    done: 2,
    es: "Consolidando y guardando dictamen…",
    en: "Consolidating and saving diagnosis…",
  },
  saving: {
    done: 2,
    es: "Consolidando y guardando dictamen…",
    en: "Consolidating and saving diagnosis…",
  },
  Completado: {
    done: 4,
    es: "Dictamen jurídico generado correctamente",
    en: "Legal diagnosis generated successfully",
  },
  done: {
    done: 4,
    es: "Dictamen jurídico generado correctamente",
    en: "Legal diagnosis generated successfully",
  },
}

function resolverEtapa(progreso) {
  const etapa = progreso?.Etapa
  const meta = etapa ? ETAPA_META[etapa] : null
  if (meta) {
    const mensajeBruto = progreso?.Mensaje
    const usarMensaje = mensajeBruto && mensajeBruto !== etapa
    return {
      done: meta.done,
      msg: usarMensaje ? mensajeBruto : meta.es,
    }
  }
  const pct = progreso?.Porcentaje ?? 0
  if (pct >= 100) return { done: 4, msg: DONE_MSG }
  if (pct >= 90) return { done: 2, msg: STEPS[2].msg }
  if (pct >= 25) return { done: 1, msg: STEPS[1].msg }
  return { done: 0, msg: STEPS[0].msg }
}

const STEPS = [
  {
    label: "Lectura e indexación de folios y documentos registrales",
    msg: "Indexando folios y documentos registrales…",
  },
  {
    label: "Auditoría de tradición y cotejo de medidas cautelares",
    msg: "Auditando cadena traditiva y medidas cautelares…",
  },
  {
    label: "Estructuración de matriz de riesgos y recomendaciones",
    msg: "Consolidando matriz de riesgos y recomendaciones…",
  },
  {
    label: "Consolidando dictamen jurídico",
    msg: "Preparando dictamen jurídico…",
  },
]

const DONE_MSG = "Dictamen jurídico generado correctamente"

function StepIndicator({ state, reduce }) {
  const t = reduce ? { duration: 0.15 } : spring
  return (
    <span className="relative flex h-6 w-6 shrink-0 items-center justify-center">
      <AnimatePresence initial={false} mode="popLayout">
        {state === "done" && (
          <motion.span
            key="done"
            initial={{ scale: 0.5, opacity: 0 }}
            animate={{ scale: 1, opacity: 1 }}
            exit={{ scale: 0.5, opacity: 0 }}
            transition={t}
            className="flex h-6 w-6 items-center justify-center rounded-full bg-black text-white"
          >
            <svg
              viewBox="0 0 24 24"
              className="h-3.5 w-3.5"
              fill="none"
              stroke="currentColor"
              strokeWidth={3}
            >
              <path d="m5 13 4 4L19 7" strokeLinecap="round" strokeLinejoin="round" />
            </svg>
          </motion.span>
        )}
        {state === "active" && (
          <motion.span
            key="active"
            initial={{ scale: 0.5, opacity: 0 }}
            animate={{ scale: 1, opacity: 1 }}
            exit={{ scale: 0.5, opacity: 0 }}
            transition={t}
            className="relative flex h-6 w-6 items-center justify-center"
          >
            <svg
              viewBox="0 0 24 24"
              className="h-6 w-6 animate-spin text-neutral-900"
            >
              <circle
                cx="12"
                cy="12"
                r="9"
                fill="none"
                stroke="currentColor"
                strokeWidth={2.5}
                strokeDasharray="30 30"
                strokeLinecap="round"
              />
            </svg>
          </motion.span>
        )}
        {state === "pending" && (
          <motion.span
            key="pending"
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            transition={t}
            className="h-2.5 w-2.5 rounded-full border-2 border-neutral-300"
          />
        )}
      </AnimatePresence>
    </span>
  )
}

function StepRow({ label, state, reduce }) {
  const status =
    state === "done" ? "Completado" : state === "active" ? "En proceso…" : "Pendiente"
  return (
    <li className="flex items-center gap-3">
      <StepIndicator state={state} reduce={reduce} />
      <span
        className={`min-w-0 flex-1 truncate text-[13px] font-medium ${
          state === "pending" ? "text-neutral-400" : "text-black"
        }`}
      >
        {label}
      </span>
      <span
        className={`shrink-0 font-mono text-[10px] font-bold uppercase tracking-widest ${
          state === "active"
            ? "text-black"
            : state === "done"
              ? "text-neutral-400"
              : "text-neutral-300"
        }`}
      >
        {status}
      </span>
    </li>
  )
}

export default function ProcessingOverlay({ onComplete, autoCompletar = true, progreso = null, onRunInBackground = null }) {
  const reduce = useReducedMotion()
  const [done, setDone] = useState(1)
  const [msgTick, setMsgTick] = useState(0)
  const onCompleteRef = useRef(onComplete)

  useEffect(() => {
    onCompleteRef.current = onComplete
  }, [onComplete])

  useEffect(() => {
    if (!autoCompletar) return undefined
    const timers = []
    for (let i = 1; i < STEPS.length; i += 1) {
      timers.push(setTimeout(() => setDone(i + 1), i * STEP_MS))
    }
    timers.push(setTimeout(() => onCompleteRef.current(), TOTAL_MS))
    return () => timers.forEach(clearTimeout)
  }, [autoCompletar])

  useEffect(() => {
    if (autoCompletar) return undefined
    const id = setInterval(() => setMsgTick((t) => t + 1), 1800)
    return () => clearInterval(id)
  }, [autoCompletar])

  const esReal = progreso !== null
  const pct = esReal ? (progreso?.Porcentaje ?? 0) : 0

  const etapaResuelta = esReal ? resolverEtapa(progreso) : null

  const activeMsg = autoCompletar
    ? done < STEPS.length
      ? STEPS[done].msg
      : DONE_MSG
    : esReal
      ? etapaResuelta.msg || STEPS[1 + (msgTick % 3)].msg
      : STEPS[1 + (msgTick % 3)].msg
  const stageIndex = autoCompletar
    ? Math.min(done, STEPS.length) - 1
    : esReal
      ? Math.min(etapaResuelta.done, STEPS.length - 1)
      : 1 + (msgTick % 3)
  const doneCount = esReal ? etapaResuelta.done : done

  return (
    <motion.div
      role="dialog"
      aria-modal="true"
      aria-label="Procesando análisis jurídico"
      initial={{ opacity: 0 }}
      animate={{ opacity: 1 }}
      exit={{ opacity: 0 }}
      transition={fade}
      className="fixed inset-0 z-50 flex items-center justify-center bg-neutral-900/40 p-4 backdrop-blur-2xl"
    >
      <motion.div
        initial={reduce ? { opacity: 0 } : { opacity: 0, scale: 0.96, y: 10 }}
        animate={{ opacity: 1, scale: 1, y: 0 }}
        exit={reduce ? { opacity: 0 } : { opacity: 0, scale: 0.97 }}
        transition={spring}
        className="w-full max-w-md rounded-3xl border border-black/10 bg-white/70 p-8 shadow-2xl backdrop-blur-3xl"
      >
        <p className="text-[10px] font-black uppercase tracking-[0.2em] text-neutral-400">
          Aukaria Legal · Auditoría en tiempo real
        </p>
        <h3 className="mt-2 text-lg font-black tracking-tight text-black">
          Analizando el folio predial
        </h3>

        <GoogleMorphLoader className="mt-7" stageIndex={stageIndex} />

        <div className="mt-5 flex h-8 items-center justify-center">
          <AnimatePresence mode="wait" initial={false}>
            <motion.p
              key={activeMsg}
              initial={{ opacity: 0, y: 4 }}
              animate={{ opacity: 1, y: 0 }}
              exit={{ opacity: 0, y: -4 }}
              transition={fade}
              className="text-center font-mono text-xs text-neutral-500"
            >
              {activeMsg}
            </motion.p>
          </AnimatePresence>
        </div>

        {esReal && (
          <div className="mt-3">
            <div className="h-1.5 w-full overflow-hidden rounded-full bg-neutral-200/70">
              <motion.div
                className="h-full rounded-full bg-black"
                initial={{ width: 0 }}
                animate={{ width: `${Math.min(pct, 100)}%` }}
                transition={{ duration: 0.3 }}
              />
            </div>
            <p className="mt-1.5 text-right font-mono text-[10px] font-bold text-neutral-500">
              {Math.min(pct, 100)}%
            </p>
          </div>
        )}

        <ul className="mt-4 flex flex-col gap-3">
          {STEPS.map((s, i) => {
            const state = i < doneCount ? "done" : i === doneCount ? "active" : "pending"
            return <StepRow key={s.label} label={s.label} state={state} reduce={reduce} />
          })}
        </ul>

        {onRunInBackground && (
          <motion.button
            type="button"
            onClick={onRunInBackground}
            whileTap={{ scale: 0.98 }}
            transition={spring}
            className="group mt-6 flex w-full items-center justify-center gap-1.5 rounded-full border border-black/10 bg-white/60 px-4 py-2.5 text-[13px] font-semibold text-neutral-600 backdrop-blur-xl transition-colors duration-150 hover:border-black/20 hover:bg-white hover:text-black"
          >
            Continuar en segundo plano
            <svg
              viewBox="0 0 24 24"
              className="h-3.5 w-3.5 transition-transform duration-200 group-hover:translate-x-0.5 group-hover:-translate-y-0.5"
              fill="none"
              stroke="currentColor"
              strokeWidth={2}
              strokeLinecap="round"
              strokeLinejoin="round"
            >
              <path d="M7 17 17 7M9 7h8v8" />
            </svg>
          </motion.button>
        )}
      </motion.div>
    </motion.div>
  )
}