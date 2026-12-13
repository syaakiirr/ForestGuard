import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, fmt, type FC, type Geo } from '../api'
import { useAuth } from '../auth'
import { DrawMap, MapView, styles } from '../map'
import { Button, DataState, Dl, ErrorBox, Field, Input, Modal, PageHeader, Panel, Ref, Select, Status, Table, Textarea, useAction, useLoad } from '../ui'

interface PermitRow { id: string; permitNo: string; holderName: string; permitType: string; isLegacy: boolean; effectiveStatus: string; validFrom: string; validTo: string; areaHa: number }

export function PermitsPage() {
  const { isStaff } = useAuth()
  const nav = useNavigate()
  const list = useLoad(() => api.get<PermitRow[]>('/api/permits'))
  const map = useLoad(() => api.get<FC>('/api/permits/map'))
  const state = useLoad(() => api.get<FC>('/api/state-boundary'))
  return (
    <>
      <PageHeader title="Permit" sub="Sempadan sah yang diluluskan. Permit tamat tempoh ditunjukkan dengan garis putus."
        actions={isStaff && <Link to="/permits/legacy" className="inline-flex min-h-11 items-center rounded border border-line bg-panel px-4 text-sm font-medium hover:bg-paper">Daftar permit sedia ada (legasi)</Link>} />
      <MapView label="Peta sempadan permit" height="min(45vh, 420px)" className="mb-5" fitTo={map.data?.features.length ? map.data : null}
        layers={[
          { id: 'state', data: state.data, style: () => styles.state },
          { id: 'permits', data: map.data, style: styles.permit, popup: (p: any) => `<b>${p.permitNo}</b><br>${p.holderName}<br>${fmt.date(p.validFrom)} – ${fmt.date(p.validTo)}`, onClick: (p: any) => nav(`/permits/${p.id}`) },
        ]} />
      <DataState loading={list.loading} error={list.error} onRetry={list.reload} empty={list.data?.length === 0}
        emptyText={isStaff ? 'Belum ada permit. Permit muncul di sini selepas permohonan diluluskan atau permit legasi didaftarkan.' : 'Syarikat anda belum mempunyai permit yang diluluskan.'}>
        <Table head={['No. permit', 'Pemegang', 'Keluasan', 'Sah', 'Status', 'Sumber']}>
          {list.data?.map((p) => (
            <tr key={p.id} className="hover:bg-paper">
              <td><Link to={`/permits/${p.id}`} className="underline underline-offset-2 hover:no-underline"><Ref>{p.permitNo}</Ref></Link></td>
              <td>{p.holderName}</td><td className="whitespace-nowrap">{fmt.ha(p.areaHa)}</td>
              <td className="whitespace-nowrap">{fmt.date(p.validFrom)} – {fmt.date(p.validTo)}</td>
              <td><Status value={p.effectiveStatus} /></td><td>{p.isLegacy ? 'Legasi' : 'ForestGuard'}</td>
            </tr>
          ))}
        </Table>
      </DataState>
    </>
  )
}

export function PermitDetailPage() {
  const { id } = useParams()
  const { has } = useAuth()
  const { data: p, error, loading, reload } = useLoad(() => api.get<any>(`/api/permits/${id}`), [id])
  const [modal, setModal] = useState<'' | 'amend' | 'status'>('')
  const [shown, setShown] = useState<number | null>(null)
  const act = useAction()
  const run = async (fn: () => Promise<unknown>) => { if ((await act.run(async () => { await fn(); return true })) === true) { setModal(''); reload() } }

  return (
    <DataState loading={loading} error={error} onRetry={reload}>
      {p && (() => {
        const b = p.boundaries.find((x: any) => x.version === (shown ?? p.currentBoundaryVersion)) ?? p.boundaries[0]
        return (
          <>
            <PageHeader title={`Permit ${p.permitNo}`} sub={<span className="flex flex-wrap items-center gap-2"><Status value={p.effectiveStatus} /> {p.holderName}{p.isLegacy && ' · didaftarkan sebagai permit legasi'}</span>}
              actions={has('Supervisor', 'Admin') && <>
                <Button variant="secondary" onClick={() => setModal('status')}>Tukar status</Button>
                <Button variant="secondary" onClick={() => setModal('amend')}>Pinda sempadan</Button>
              </>} />
            <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_380px]">
              <div className="min-w-0 space-y-3">
                <MapView label="Peta sempadan permit" height="min(55vh, 520px)" fitTo={b?.geometry}
                  layers={[{ id: `b${b?.version}`, data: b ? { type: 'FeatureCollection', features: [{ type: 'Feature', geometry: b.geometry, properties: { status: p.effectiveStatus } }] } : null, style: styles.permit }]} />
                <div className="flex flex-wrap items-center gap-2 text-sm">
                  <span className="text-ink-soft">Versi sempadan sah:</span>
                  {p.boundaries.map((x: any) => (
                    <button key={x.version} onClick={() => setShown(x.version)} aria-pressed={b?.version === x.version}
                      className={`min-h-11 rounded border px-3 ${b?.version === x.version ? 'border-forest bg-forest-soft text-forest' : 'border-line bg-panel hover:bg-paper'}`}>
                      v{x.version} · dari {fmt.date(x.effectiveFrom)}{x.effectiveTo ? ` hingga ${fmt.date(x.effectiveTo)}` : ''}
                    </button>
                  ))}
                </div>
                {b && <p className="text-sm text-ink-soft">v{b.version}: {b.reason} · {fmt.ha(b.areaHa)}</p>}
              </div>
              <div className="space-y-4">
                <Panel title="Butiran">
                  <Dl items={[
                    ['Jenis', p.permitType], ['Pihak berkuasa', p.approvalAuthority], ['Diluluskan', fmt.dateTime(p.approvedAt)],
                    ['Sah', `${fmt.date(p.validFrom)} – ${fmt.date(p.validTo)}`], ['Syarat', p.conditions || '–'],
                    ['Permohonan', p.applicationId ? <Link className="text-forest underline" to={`/applications/${p.applicationId}`}>Lihat permohonan</Link> : '–'],
                  ]} />
                </Panel>
                <Panel title="Sejarah status">
                  <ol className="space-y-2 text-sm">
                    {p.statusHistory.map((s: any, i: number) => (
                      <li key={i}><Status value={s.status} /> berkuat kuasa {fmt.date(s.effectiveFrom)}{s.reason && <span className="block text-ink-soft">{s.reason}</span>}</li>
                    ))}
                  </ol>
                </Panel>
              </div>
            </div>
            <Modal title="Pinda sempadan permit" open={modal === 'amend'} onClose={() => setModal('')}>
              <AmendForm initial={p.boundaries[0].geometry} busy={act.busy} error={act.error} onSubmit={(body) => run(() => api.post(`/api/permits/${id}/amend-boundary`, body))} />
            </Modal>
            <Modal title="Tukar status permit" open={modal === 'status'} onClose={() => setModal('')}>
              <StatusForm busy={act.busy} error={act.error} onSubmit={(body) => run(() => api.post(`/api/permits/${id}/status`, body))} />
            </Modal>
          </>
        )
      })()}
    </DataState>
  )
}

function AmendForm({ initial, busy, error, onSubmit }: { initial: Geo; busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [geom, setGeom] = useState<Geo | null>(initial)
  const [effectiveFrom, setEff] = useState(new Date().toISOString().slice(0, 10))
  const [reason, setReason] = useState('')
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ geometry: geom, effectiveFrom, reason }) }}>
      <DrawMap value={geom} onChange={setGeom} height="320px" label="Peta untuk meminda sempadan" />
      <p className="text-xs text-ink-soft">Guna mod sunting (ikon pensel) untuk mengalih bucu. Sempadan lama kekal dalam sejarah dan masih digunakan untuk pemerhatian sebelum tarikh berkuat kuasa.</p>
      <Field label="Berkuat kuasa dari"><Input type="date" required value={effectiveFrom} onChange={(e) => setEff(e.target.value)} /></Field>
      <Field label="Sebab pindaan"><Textarea required value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || !geom}>Simpan versi sempadan baharu</Button>
    </form>
  )
}

function StatusForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [f, setF] = useState({ status: 'Suspended', effectiveFrom: new Date().toISOString().slice(0, 10), reason: '' })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit(f) }}>
      <Field label="Status baharu"><Select value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}>
        <option value="Active">Aktif</option><option value="Suspended">Digantung</option><option value="Revoked">Dibatalkan</option><option value="Closed">Ditutup</option>
      </Select></Field>
      <Field label="Berkuat kuasa dari"><Input type="date" required value={f.effectiveFrom} onChange={(e) => setF({ ...f, effectiveFrom: e.target.value })} /></Field>
      <Field label="Sebab"><Textarea required value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>Rekod perubahan status</Button>
    </form>
  )
}

export function LegacyPermitPage() {
  const nav = useNavigate()
  const companies = useLoad(() => api.get<any[]>('/api/companies'))
  const state = useLoad(() => api.get<FC>('/api/state-boundary'))
  const permits = useLoad(() => api.get<FC>('/api/permits/map'))
  const [geom, setGeom] = useState<Geo | null>(null)
  const [f, setF] = useState({ permitNo: '', holderName: '', companyId: '', permitType: 'Logging', approvalAuthority: 'Jabatan Perhutanan Negeri Pahang', validFrom: '', validTo: '', conditions: '', status: 'Active', notes: '' })
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  const a = useAction()
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const r = await a.run(() => api.post<{ id: string }>('/api/permits/legacy', { ...f, companyId: f.companyId || null, geometry: geom }))
    if (r) nav(`/permits/${r.id}`)
  }
  return (
    <>
      <PageHeader title="Daftar permit legasi" sub="Untuk permit yang masih sah tetapi dikeluarkan di luar ForestGuard. Tanpa pendaftaran ini, aktiviti sah di kawasan tersebut akan dikesan sebagai amaran." />
      <form onSubmit={submit} className="grid gap-5 lg:grid-cols-[minmax(0,1fr)_360px]">
        <DrawMap value={geom} onChange={setGeom} height="min(62vh, 620px)" label="Peta untuk melukis sempadan permit legasi"
          layers={[{ id: 'state', data: state.data, style: () => styles.state }, { id: 'permits', data: permits.data, style: styles.permit }]} />
        <div className="space-y-3">
          <Field label="No. permit / lesen"><Input required value={f.permitNo} onChange={set('permitNo')} /></Field>
          <Field label="Nama pemegang"><Input required value={f.holderName} onChange={set('holderName')} /></Field>
          <Field label="Syarikat berdaftar (jika ada)"><Select value={f.companyId} onChange={set('companyId')}>
            <option value="">Tiada / belum berdaftar</option>
            {companies.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
          </Select></Field>
          <Field label="Jenis permit"><Input required value={f.permitType} onChange={set('permitType')} /></Field>
          <Field label="Pihak berkuasa"><Input required value={f.approvalAuthority} onChange={set('approvalAuthority')} /></Field>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Sah dari"><Input type="date" required value={f.validFrom} onChange={set('validFrom')} /></Field>
            <Field label="Sah hingga"><Input type="date" required value={f.validTo} onChange={set('validTo')} /></Field>
          </div>
          <Field label="Status semasa"><Select value={f.status} onChange={set('status')}><option value="Active">Aktif</option><option value="Suspended">Digantung</option><option value="Revoked">Dibatalkan</option><option value="Closed">Ditutup</option></Select></Field>
          <Field label="Syarat"><Textarea value={f.conditions} onChange={set('conditions')} /></Field>
          <Field label="Nota sumber (rujukan fail, pegawai)"><Input value={f.notes} onChange={set('notes')} /></Field>
          <ErrorBox error={a.error} />
          <Button type="submit" disabled={a.busy || !geom}>{a.busy ? 'Menyimpan…' : 'Daftar permit legasi'}</Button>
          {!geom && <p className="text-xs text-ink-soft">Lukis sempadan permit pada peta dahulu.</p>}
        </div>
      </form>
    </>
  )
}
