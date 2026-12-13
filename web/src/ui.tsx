import { useCallback, useEffect, useRef, useState, type ButtonHTMLAttributes, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react'
import { ApiError } from './api'

/** Fetch helper with explicit loading / error / data states (R-27). */
export function useLoad<T>(fn: () => Promise<T>, deps: unknown[] = []) {
  const [data, setData] = useState<T | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(true)
  const fnRef = useRef(fn)
  fnRef.current = fn
  const reload = useCallback(() => {
    setLoading(true)
    setError(null)
    return fnRef.current().then(setData).catch((e: unknown) => setError(e instanceof Error ? e.message : String(e))).finally(() => setLoading(false))
  }, [])
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { reload() }, deps)
  return { data, error, loading, reload, setData }
}

/** Wraps a mutating action: tracks busy state and surfaces API validation errors. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<{ message: string; errors: string[] } | null>(null)
  const run = useCallback(async <T,>(fn: () => Promise<T>): Promise<T | undefined> => {
    setBusy(true)
    setError(null)
    try {
      return await fn()
    } catch (e) {
      setError(e instanceof ApiError ? { message: e.message, errors: e.errors } : { message: String(e), errors: [] })
      return undefined
    } finally {
      setBusy(false)
    }
  }, [])
  return { busy, error, run, clear: () => setError(null) }
}

export function DataState({ loading, error, empty, emptyText, onRetry, children }: {
  loading: boolean; error: string | null; empty?: boolean; emptyText?: ReactNode; onRetry?: () => void; children: ReactNode
}) {
  if (loading) return <p className="py-8 text-sm text-ink-soft" role="status">Memuatkan…</p>
  if (error) return (
    <div className="my-4 rounded border border-rust/40 bg-rust-soft px-4 py-3 text-sm text-rust" role="alert">
      <p className="font-medium">Data tidak dapat dimuatkan.</p>
      <p className="mt-1">{error}</p>
      {onRetry && <button onClick={onRetry} className="mt-2 underline underline-offset-2 hover:no-underline">Cuba semula</button>}
    </div>
  )
  if (empty) return <div className="my-4 rounded border border-dashed border-line px-4 py-8 text-center text-sm text-ink-soft">{emptyText ?? 'Tiada rekod.'}</div>
  return <>{children}</>
}

export function ErrorBox({ error }: { error: { message: string; errors: string[] } | null }) {
  if (!error) return null
  const extra = error.errors.filter((e) => e !== error.message)
  return (
    <div className="rounded border border-rust/40 bg-rust-soft px-3 py-2 text-sm text-rust" role="alert">
      <p className="font-medium">{error.message}</p>
      {extra.length > 0 && <ul className="mt-1 list-disc pl-5">{extra.map((e) => <li key={e}>{e}</li>)}</ul>}
    </div>
  )
}

type Variant = 'primary' | 'secondary' | 'danger' | 'ghost'
const variants: Record<Variant, string> = {
  primary: 'bg-forest text-white hover:bg-[#163a2b] active:bg-[#0f2a1f] disabled:bg-[#8aa597]',
  secondary: 'bg-panel text-ink border border-line hover:border-ink-soft hover:bg-paper active:bg-[#ebe9e2] disabled:text-ink-soft',
  danger: 'bg-rust text-white hover:bg-[#8a2f12] active:bg-[#70250d] disabled:bg-[#cf9c8a]',
  ghost: 'text-forest hover:bg-forest-soft active:bg-[#d2e0d7] disabled:text-ink-soft',
}

export function Button({ variant = 'primary', className = '', ...p }: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: Variant }) {
  return <button {...p} className={`inline-flex min-h-11 items-center justify-center gap-2 rounded px-4 text-sm font-medium transition-colors ${variants[variant]} ${className}`} />
}

export function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <label className="block text-sm">
      <span className="mb-1 block font-medium text-ink">{label}</span>
      {children}
      {hint && <span className="mt-1 block text-xs text-ink-soft">{hint}</span>}
    </label>
  )
}

const inputCls = 'block w-full min-h-11 rounded border border-line bg-panel px-3 py-2 text-sm text-ink placeholder:text-[#6b7570] hover:border-ink-soft focus-visible:border-forest disabled:bg-paper'
export const Input = (p: InputHTMLAttributes<HTMLInputElement>) => <input {...p} className={`${inputCls} ${p.className ?? ''}`} />
export const Select = (p: SelectHTMLAttributes<HTMLSelectElement>) => <select {...p} className={`${inputCls} ${p.className ?? ''}`} />
export const Textarea = (p: TextareaHTMLAttributes<HTMLTextAreaElement>) => <textarea rows={3} {...p} className={`${inputCls} ${p.className ?? ''}`} />

export function PageHeader({ title, sub, actions }: { title: string; sub?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="mb-5 flex flex-wrap items-end justify-between gap-3 border-b border-line pb-4">
      <div className="min-w-0">
        <h1 className="text-xl font-semibold text-ink">{title}</h1>
        {sub && <div className="mt-1 text-sm text-ink-soft">{sub}</div>}
      </div>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </div>
  )
}

export function Panel({ title, children, className = '', actions }: { title?: string; children: ReactNode; className?: string; actions?: ReactNode }) {
  return (
    <section className={`rounded border border-line bg-panel ${className}`}>
      {title && (
        <header className="flex items-center justify-between gap-2 border-b border-line px-4 py-2.5">
          <h2 className="text-sm font-semibold text-ink">{title}</h2>
          {actions}
        </header>
      )}
      <div className="p-4">{children}</div>
    </section>
  )
}

/** Identity motif: reference numbers rendered as a survey tag (mono, hairline). */
export const Ref = ({ children }: { children: ReactNode }) => (
  <span className="inline-block rounded-sm border border-line bg-paper px-1.5 py-px font-mono text-[12px] text-ink">{children}</span>
)

type Tone = 'forest' | 'rust' | 'amber' | 'slate'
const tones: Record<Tone, string> = {
  forest: 'bg-forest-soft text-forest',
  rust: 'bg-rust-soft text-rust',
  amber: 'bg-amber-soft text-amber',
  slate: 'bg-slate-soft text-slate',
}
export const Tag = ({ tone = 'slate', children }: { tone?: Tone; children: ReactNode }) => (
  <span className={`inline-block rounded-sm px-1.5 py-0.5 text-xs font-medium ${tones[tone]}`}>{children}</span>
)

const labels: Record<string, [string, Tone]> = {
  // application
  Draft: ['Draf', 'slate'], Submitted: ['Dihantar', 'amber'], UnderReview: ['Dalam semakan', 'amber'],
  InformationRequested: ['Maklumat diminta', 'rust'], Approved: ['Diluluskan', 'forest'], Rejected: ['Ditolak', 'slate'], Withdrawn: ['Ditarik balik', 'slate'],
  // permit
  Active: ['Aktif', 'forest'], Expired: ['Tamat tempoh', 'slate'], Suspended: ['Digantung', 'rust'], Revoked: ['Dibatalkan', 'rust'], Closed: ['Ditutup', 'slate'], NotYetValid: ['Belum berkuat kuasa', 'amber'],
  // company
  PendingVerification: ['Menunggu pengesahan', 'amber'], Verified: ['Disahkan', 'forest'],
  // alert
  New: ['Baharu', 'rust'], Assigned: ['Ditugaskan', 'amber'], FieldVerification: ['Pengesahan lapangan', 'amber'], Resolved: ['Selesai', 'forest'], Dismissed: ['Ditolak', 'slate'],
  High: ['Tinggi', 'rust'], Medium: ['Sederhana', 'amber'], Low: ['Rendah', 'slate'],
  // jobs / tiles
  Queued: ['Dalam giliran', 'slate'], Running: ['Sedang diproses', 'amber'], Completed: ['Selesai', 'forest'], InsufficientImagery: ['Imej tidak mencukupi', 'amber'],
  NoScenes: ['Tiada imej baharu', 'slate'], Failed: ['Gagal', 'rust'], Cancelled: ['Dibatalkan', 'slate'], AwaitingImagery: ['Menunggu imej', 'amber'], NeverProcessed: ['Belum diproses', 'slate'],
  // permit match
  WithinActivePermit: ['Dalam permit aktif', 'forest'], PartiallyOutsidePermit: ['Melepasi sempadan permit', 'rust'], OutsidePermit: ['Di luar permit', 'rust'],
  ExpiredPermit: ['Permit tamat tempoh', 'rust'], SuspendedOrRevokedPermit: ['Permit digantung/dibatalkan', 'rust'], NotYetValidPermit: ['Sebelum permit berkuat kuasa', 'rust'],
  // case
  Open: ['Dibuka', 'amber'], PendingClosure: ['Menunggu penutupan', 'amber'],
}
export function Status({ value }: { value?: string | null }) {
  if (!value) return <span className="text-ink-soft">–</span>
  const [text, tone] = labels[value] ?? [value, 'slate']
  return <Tag tone={tone}>{text}</Tag>
}
export const statusLabel = (v: string) => labels[v]?.[0] ?? v

export const categoryLabel: Record<string, string> = {
  PermanentReservedForest: 'Hutan Simpanan Kekal', StateLandForest: 'Hutan Tanah Kerajaan', WildlifeReserve: 'Rizab Hidupan Liar',
  NationalPark: 'Taman Negara', OtherForest: 'Hutan lain', ProtectedZone: 'Zon dilindungi', Unclassified: 'Tidak dikelaskan (jurang data)',
}

export const outcomeLabel: Record<string, string> = {
  ConfirmedUnauthorizedClearing: 'Disahkan: penebangan tanpa kebenaran', AuthorizedActivity: 'Aktiviti yang dibenarkan', NaturalCause: 'Punca semula jadi',
  OtherLandUseChange: 'Perubahan guna tanah lain', FalsePositive: 'Pengesanan palsu', Inconclusive: 'Tidak muktamad',
}

/** Accessible modal dialog: Escape closes, focus moves inside (R-26, R-32). */
export function Modal({ title, open, onClose, children }: { title: string; open: boolean; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const d = ref.current
    if (!d) return
    if (open && !d.open) d.showModal()
    if (!open && d.open) d.close()
  }, [open])
  return (
    <dialog ref={ref} onClose={onClose} aria-labelledby="modal-title"
      className="m-auto w-[min(560px,calc(100vw-2rem))] rounded border border-line bg-panel p-0 text-ink backdrop:bg-black/40">
      <div className="flex items-center justify-between border-b border-line px-4 py-3">
        <h2 id="modal-title" className="text-base font-semibold">{title}</h2>
        <button onClick={onClose} aria-label="Tutup" className="min-h-11 min-w-11 rounded text-xl leading-none text-ink-soft hover:bg-paper hover:text-ink">×</button>
      </div>
      <div className="max-h-[75vh] overflow-y-auto p-4">{open && children}</div>
    </dialog>
  )
}

export function Table({ head, children }: { head: ReactNode[]; children: ReactNode }) {
  return (
    <div className="overflow-x-auto rounded border border-line bg-panel">
      <table className="w-full min-w-[640px] border-collapse text-sm">
        <thead className="bg-paper text-left text-xs font-semibold text-ink-soft">
          <tr>{head.map((h, i) => <th key={i} className="border-b border-line px-3 py-2">{h}</th>)}</tr>
        </thead>
        <tbody className="[&>tr]:border-b [&>tr]:border-line [&>tr:last-child]:border-0 [&_td]:px-3 [&_td]:py-2 [&_td]:align-top">{children}</tbody>
      </table>
    </div>
  )
}

export function Dl({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-[minmax(110px,max-content)_1fr] gap-x-4 gap-y-1.5 text-sm">
      {items.map(([k, v]) => [<dt key={k + 'k'} className="text-ink-soft">{k}</dt>, <dd key={k + 'v'} className="min-w-0 break-words">{v}</dd>])}
    </dl>
  )
}
