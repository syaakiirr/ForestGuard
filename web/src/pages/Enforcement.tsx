import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, download, fmt, type FC } from '../api'
import { useAuth } from '../auth'
import { MapView, styles } from '../map'
import { Button, DataState, Dl, ErrorBox, Field, Input, Modal, PageHeader, Panel, Ref, Select, Status, Table, Textarea, categoryLabel, outcomeLabel, statusLabel, useAction, useLoad } from '../ui'

interface AlertRow {
  id: string; referenceNo: string; reason: string; priority: string; status: string; forestCategory: string; district?: string; permitMatch: string
  createdAt: string; assignedTo?: string; areaHa: number; areaOutsidePermitHa: number; firstObserved: string; lastObserved: string; score: number; permitNo?: string; inProtectedZone: boolean
}

const NOTICE = 'Amaran ini ialah potensi penebangan tanpa kebenaran berdasarkan perubahan imej satelit. Ia bukan penemuan kesalahan. Punca lain (kebakaran, tanah runtuh, ribut, pembangunan) mesti diketepikan melalui semakan pegawai dan pengesahan lapangan.'

export function OverviewPage() {
  const nav = useNavigate()
  const s = useLoad(() => api.get<any>('/api/reports/summary'))
  const alerts = useLoad(() => api.get<FC>('/api/alerts/geojson'))
  const high = useLoad(() => api.get<AlertRow[]>('/api/alerts?priority=High&status=New&take=8'))
  const state = useLoad(() => api.get<FC>('/api/state-boundary'))
  const permits = useLoad(() => api.get<FC>('/api/permits/map?activeOnly=true'))
  const d = s.data
  const tile = (k: string) => d?.monitoring.byStatus.find((x: any) => x.status === k)?.count ?? 0
  return (
    <>
      <PageHeader title="Ringkasan pemantauan" sub="Amaran terbuka di peta, permohonan menunggu, dan liputan imej satelit seluruh Pahang." />
      <DataState loading={s.loading} error={s.error} onRetry={s.reload}>
        {d && (
          <div className="mb-5 flex flex-wrap gap-x-8 gap-y-3 border-b border-line pb-5 text-sm">
            <Link to="/alerts" className="group"><span className="block text-3xl font-semibold text-rust group-hover:underline">{d.alerts.open}</span>amaran terbuka, {d.alerts.highOpen} keutamaan tinggi</Link>
            <Link to="/applications" className="group"><span className="block text-3xl font-semibold text-ink group-hover:underline">{d.permits.pendingApplications}</span>permohonan menunggu semakan</Link>
            <Link to="/permits" className="group"><span className="block text-3xl font-semibold text-forest group-hover:underline">{d.permits.active}</span>permit aktif ({d.permits.legacy} legasi)</Link>
            <Link to="/monitoring" className="group"><span className="block text-3xl font-semibold text-ink group-hover:underline">{tile('Completed')}/{d.monitoring.tiles}</span>tile diproses, {tile('AwaitingImagery')} menunggu imej</Link>
            {d.companies.pendingVerification > 0 && <Link to="/companies" className="group"><span className="block text-3xl font-semibold text-amber group-hover:underline">{d.companies.pendingVerification}</span>syarikat menunggu pengesahan</Link>}
          </div>
        )}
      </DataState>
      <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_380px]">
        <MapView label="Peta amaran terbuka" height="min(62vh, 640px)"
          layers={[
            { id: 'state', data: state.data, style: () => styles.state },
            { id: 'permits', data: permits.data, style: styles.permit, popup: (p: any) => `<b>${p.permitNo}</b><br>${p.holderName}` },
            { id: 'alerts', data: alerts.data, points: true, style: (p: any) => ({ color: '#fff', weight: 1.5, fillColor: p?.priority === 'High' ? '#a63a17' : p?.priority === 'Medium' ? '#b07a1f' : '#45505a', fillOpacity: 0.95 }), popup: (p: any) => `<b>${p.referenceNo}</b><br>${statusLabel(p.priority)} · ${fmt.ha(p.areaHa)}`, onClick: (p: any) => nav(`/alerts/${p.id}`) },
          ]} />
        <Panel title="Amaran baharu keutamaan tinggi">
          <DataState loading={high.loading} error={high.error} onRetry={high.reload} empty={high.data?.length === 0} emptyText="Tiada amaran baharu keutamaan tinggi.">
            <ul className="divide-y divide-line text-sm">
              {high.data?.map((a) => (
                <li key={a.id} className="py-2.5">
                  <Link to={`/alerts/${a.id}`} className="font-medium text-forest underline underline-offset-2 hover:no-underline"><Ref>{a.referenceNo}</Ref></Link>
                  <span className="ml-2">{fmt.ha(a.areaHa)}</span>
                  <p className="mt-0.5 text-ink-soft">{a.reason}</p>
                </li>
              ))}
            </ul>
          </DataState>
        </Panel>
      </div>
    </>
  )
}

export function AlertsPage() {
  const [status, setStatus] = useState('open')
  const [priority, setPriority] = useState('')
  const [mine, setMine] = useState(false)
  const q = new URLSearchParams({ ...(status !== 'open' && status && { status }), ...(priority && { priority }), ...(mine && { mine: 'true' }) })
  const { data, error, loading, reload } = useLoad(() => api.get<AlertRow[]>(`/api/alerts?${q}`), [status, priority, mine])
  const rows = status === 'open' ? data?.filter((a) => !['Resolved', 'Dismissed'].includes(a.status)) : data
  const a = useAction()
  return (
    <>
      <PageHeader title="Amaran" sub="Potensi penebangan tanpa kebenaran untuk disemak pegawai. Disusun mengikut keutamaan."
        actions={<Button variant="secondary" disabled={a.busy} onClick={() => a.run(() => download('/api/reports/alerts.csv', 'forestguard-amaran.csv'))}>Eksport CSV</Button>} />
      <ErrorBox error={a.error} />
      <div className="mb-4 flex flex-wrap items-end gap-3">
        <div className="w-48"><Field label="Status"><Select value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="open">Terbuka</option><option value="">Semua</option>
          {['New', 'Assigned', 'UnderReview', 'FieldVerification', 'Resolved', 'Dismissed'].map((s) => <option key={s} value={s}>{statusLabel(s)}</option>)}
        </Select></Field></div>
        <div className="w-40"><Field label="Keutamaan"><Select value={priority} onChange={(e) => setPriority(e.target.value)}>
          <option value="">Semua</option><option value="High">Tinggi</option><option value="Medium">Sederhana</option><option value="Low">Rendah</option>
        </Select></Field></div>
        <label className="flex min-h-11 items-center gap-2 text-sm"><input type="checkbox" checked={mine} onChange={(e) => setMine(e.target.checked)} className="size-4 accent-forest" /> Ditugaskan kepada saya</label>
      </div>
      <DataState loading={loading} error={error} onRetry={reload} empty={rows?.length === 0} emptyText="Tiada amaran yang sepadan dengan penapis.">
        <Table head={['Rujukan', 'Keutamaan', 'Status', 'Padanan permit', 'Keluasan', 'Kategori hutan', 'Dikesan', 'Pegawai']}>
          {rows?.map((r) => (
            <tr key={r.id} className="hover:bg-paper">
              <td><Link to={`/alerts/${r.id}`} className="underline underline-offset-2 hover:no-underline"><Ref>{r.referenceNo}</Ref></Link></td>
              <td><Status value={r.priority} /></td><td><Status value={r.status} /></td><td><Status value={r.permitMatch} /></td>
              <td className="whitespace-nowrap">{fmt.ha(r.areaHa)}</td><td>{categoryLabel[r.forestCategory] ?? r.forestCategory}</td>
              <td className="whitespace-nowrap">{fmt.date(r.lastObserved)}</td><td>{r.assignedTo ?? '–'}</td>
            </tr>
          ))}
        </Table>
      </DataState>
    </>
  )
}

export function AlertDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const { has } = useAuth()
  const { data: a, error, loading, reload } = useLoad(() => api.get<any>(`/api/alerts/${id}`), [id])
  const officers = useLoad(() => api.get<any[]>('/api/officers'))
  const permits = useLoad(() => api.get<FC>('/api/permits/map'))
  const zones = useLoad(() => api.get<FC>('/api/forest-zones'))
  const act = useAction()
  const [modal, setModal] = useState<'' | 'assign' | 'review' | 'case'>('')
  const run = async (fn: () => Promise<unknown>, after?: (r: any) => void) => {
    const r = await act.run(async () => (await fn()) ?? true)
    if (r !== undefined) { setModal(''); after ? after(r) : reload() }
  }
  const closed = a && ['Resolved', 'Dismissed'].includes(a.status)

  return (
    <DataState loading={loading} error={error} onRetry={reload}>
      {a && (
        <>
          <PageHeader title={`Amaran ${a.referenceNo}`}
            sub={<span className="flex flex-wrap items-center gap-2"><Status value={a.priority} /><Status value={a.status} /><Status value={a.permitMatch} />{a.assignedTo && <span>Pegawai: {a.assignedTo.fullName}</span>}</span>}
            actions={<>
              {!closed && <Button variant="secondary" onClick={() => setModal('assign')}>Tugaskan</Button>}
              {!closed && <Button variant="secondary" onClick={() => setModal('review')}>Kemas kini status</Button>}
              {!closed && a.cases.every((c: any) => c.status === 'Closed') && <Button onClick={() => setModal('case')}>Buka kes siasatan</Button>}
              <Button variant="secondary" disabled={act.busy} onClick={() => act.run(() => download(`/api/alerts/${id}/evidence-package`, `${a.referenceNo}-bukti.zip`))}>Muat turun pakej bukti</Button>
            </>} />
          <p className="mb-4 rounded border border-line bg-paper px-3 py-2 text-sm text-ink-soft">{NOTICE}</p>
          <ErrorBox error={act.error} />
          <div className="mb-4 rounded border border-rust/30 bg-rust-soft px-4 py-3 text-sm text-rust"><b>Sebab:</b> {a.reason}</div>
          <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_400px]">
            <div className="min-w-0 space-y-4">
              <MapView label="Peta kawasan perubahan" height="min(50vh, 480px)" fitTo={a.change.geometry}
                layers={[
                  { id: 'zones', data: zones.data, style: styles.zone, popup: (p: any) => `<b>${p.name}</b><br>${categoryLabel[p.category] ?? p.category}` },
                  { id: 'permits', data: permits.data, style: styles.permit, popup: (p: any) => `<b>${p.permitNo}</b><br>${p.holderName}<br>${statusLabel(p.status)}` },
                  { id: 'change', data: { type: 'FeatureCollection', features: [{ type: 'Feature', geometry: a.change.geometry, properties: { permitMatch: a.permitMatch } }] }, style: styles.change },
                ]} />
              <Panel title="Imej sebelum dan selepas (Sentinel-2, komposit median)">
                {a.change.evidenceUrl ? (
                  <figure>
                    <img src={a.change.evidenceUrl} alt={`Imej satelit sebelum, selepas dan kawasan kehilangan hutan bertanda merah untuk amaran ${a.referenceNo}`} width={1038} height={342} className="h-auto w-full rounded border border-line" />
                    <figcaption className="mt-2 text-xs text-ink-soft">
                      Garis dasar {fmt.date(a.change.baselineStart)} – {fmt.date(a.change.baselineEnd)} · perbandingan {fmt.date(a.change.firstObserved)} – {fmt.date(a.change.lastObserved)}. Merah: piksel kehilangan kanopi yang dikesan.
                    </figcaption>
                  </figure>
                ) : <p className="text-sm text-ink-soft">Tiada imej bukti untuk perubahan ini.</p>}
              </Panel>
              {a.job.overviewUrl && (
                <details className="rounded border border-line bg-panel p-4 text-sm">
                  <summary className="font-medium">Gambaran keseluruhan tile pemprosesan</summary>
                  <img src={a.job.overviewUrl} alt="Gambaran keseluruhan tile: sebelum, selepas dan semua kehilangan dikesan" width={3360} height={1110} loading="lazy" className="mt-3 h-auto w-full rounded border border-line" />
                </details>
              )}
            </div>
            <div className="space-y-4">
              <Panel title="Perubahan dikesan">
                <Dl items={[
                  ['Keluasan', fmt.ha(a.change.areaHa)], ['Di luar permit', fmt.ha(a.change.areaOutsidePermitHa)],
                  ['Kategori hutan', categoryLabel[a.change.forestCategory] ?? a.change.forestCategory], ['Zon', a.change.forestZoneName ?? '–'],
                  ['Daerah hutan', a.change.district ?? '–'], ['Permit berkaitan', a.change.permitNo ? <Link className="text-forest underline" to={`/permits/${a.change.permitId}`}>{a.change.permitNo}</Link> : '–'],
                  ['Pertindihan permit', `${Math.round(a.change.permitOverlapFraction * 100)}%`],
                  ['ΔNDVI / ΔNBR', `${a.change.meanDeltaNdvi.toFixed(3)} / ${a.change.meanDeltaNbr.toFixed(3)}`],
                  ['NDVI sebelum → selepas', `${a.change.meanNdviBefore.toFixed(2)} → ${a.change.meanNdviAfter.toFixed(2)}`],
                  ['Skor kekuatan perubahan', <span key="s">{a.change.score.toFixed(2)} <span className="text-xs text-ink-soft">(0–1, bukan kebarangkalian kesalahan)</span></span>],
                  ['Cerapan sah minimum', a.change.minObservations], ['Bendera kualiti', a.change.qualityFlags.length ? a.change.qualityFlags.join(', ') : 'tiada'],
                  ['Algoritma', `${a.change.algorithm} ${a.change.algorithmVersion}`],
                ]} />
              </Panel>
              {a.cases.length > 0 && (
                <Panel title="Kes siasatan">
                  <ul className="text-sm">{a.cases.map((c: any) => <li key={c.id}><Link className="text-forest underline" to={`/investigations/${c.id}`}><Ref>{c.caseNo}</Ref></Link> <Status value={c.status} />{c.outcome && ` · ${outcomeLabel[c.outcome]}`}</li>)}</ul>
                </Panel>
              )}
              {a.outcome && <Panel title="Keputusan"><p className="text-sm"><b>{outcomeLabel[a.outcome] ?? a.outcome}</b></p><p className="mt-1 whitespace-pre-wrap text-sm">{a.resolutionNote}</p></Panel>}
              <Panel title={`Imej satelit digunakan (${a.scenes.length})`}>
                <ul className="max-h-48 space-y-1 overflow-y-auto font-mono text-[11px] text-ink-soft">
                  {a.scenes.map((s: any) => <li key={s.period + s.id}>{s.period === 'before' ? 'sebelum' : 'selepas'} · {s.acquiredAt.slice(0, 10)} · awan {s.cloudCover?.toFixed(0)}% · <span className="break-all">{s.id}</span></li>)}
                </ul>
              </Panel>
              <Panel title="Sejarah tindakan">
                {a.history.length === 0 ? <p className="text-sm text-ink-soft">Belum ada tindakan.</p> : (
                  <ol className="space-y-2 text-sm">{a.history.map((h: any, i: number) => <li key={i}><b>{h.action}</b> · {h.userEmail ?? 'sistem'}<span className="block text-xs text-ink-soft">{fmt.dateTime(h.at)}</span></li>)}</ol>
                )}
              </Panel>
            </div>
          </div>

          <Modal title="Tugaskan amaran" open={modal === 'assign'} onClose={() => setModal('')}>
            <AssignForm officers={officers.data ?? []} busy={act.busy} error={act.error} onSubmit={(b) => run(() => api.post(`/api/alerts/${id}/assign`, b))} />
          </Modal>
          <Modal title="Kemas kini status amaran" open={modal === 'review'} onClose={() => setModal('')}>
            <ReviewForm busy={act.busy} error={act.error} onSubmit={(b) => run(() => api.post(`/api/alerts/${id}/review`, b))} />
          </Modal>
          <Modal title="Buka kes siasatan" open={modal === 'case'} onClose={() => setModal('')}>
            <CaseForm officers={officers.data ?? []} busy={act.busy} error={act.error} canPickLead={has('Supervisor', 'Admin')}
              onSubmit={(b) => run(() => api.post<{ id: string }>('/api/investigations', { ...b, alertId: id }), (r) => nav(`/investigations/${r.id}`))} />
          </Modal>
        </>
      )}
    </DataState>
  )
}

function AssignForm({ officers, busy, error, onSubmit }: { officers: any[]; busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [officerId, setO] = useState(officers[0]?.id ?? '')
  const [note, setNote] = useState('')
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ officerId, note }) }}>
      <Field label="Pegawai"><Select required value={officerId} onChange={(e) => setO(e.target.value)}>{officers.map((o) => <option key={o.id} value={o.id}>{o.fullName} ({o.email})</option>)}</Select></Field>
      <Field label="Nota"><Input value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || !officerId}>Tugaskan</Button>
    </form>
  )
}

function ReviewForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [status, setStatus] = useState('UnderReview')
  const [note, setNote] = useState('')
  const [outcome, setOutcome] = useState('FalsePositive')
  const closing = status === 'Resolved' || status === 'Dismissed'
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ status, note, outcome: closing ? outcome : null }) }}>
      <Field label="Status"><Select value={status} onChange={(e) => setStatus(e.target.value)}>
        {['UnderReview', 'FieldVerification', 'Resolved', 'Dismissed'].map((s) => <option key={s} value={s}>{statusLabel(s)}</option>)}
      </Select></Field>
      {closing && <Field label="Keputusan"><Select value={outcome} onChange={(e) => setOutcome(e.target.value)}>{Object.entries(outcomeLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>}
      <Field label={closing ? 'Justifikasi (wajib)' : 'Nota'}><Textarea required={closing} value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>Simpan</Button>
    </form>
  )
}

function CaseForm({ officers, busy, error, onSubmit, canPickLead }: { officers: any[]; busy: boolean; error: any; canPickLead: boolean; onSubmit: (b: any) => void }) {
  const [lead, setLead] = useState('')
  const [note, setNote] = useState('')
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ leadOfficerId: lead || null, note }) }}>
      {canPickLead && <Field label="Pegawai utama" hint="Kosongkan untuk tugaskan kepada anda."><Select value={lead} onChange={(e) => setLead(e.target.value)}><option value="">Saya</option>{officers.map((o) => <option key={o.id} value={o.id}>{o.fullName}</option>)}</Select></Field>}
      <Field label="Nota awal"><Textarea value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>Buka kes</Button>
    </form>
  )
}

export function InvestigationsPage() {
  const [status, setStatus] = useState('')
  const { data, error, loading, reload } = useLoad(() => api.get<any[]>(`/api/investigations${status ? `?status=${status}` : ''}`), [status])
  return (
    <>
      <PageHeader title="Siasatan" sub="Kes yang dibuka daripada amaran: lawatan lapangan, bukti dan keputusan." />
      <div className="mb-4 w-52"><Field label="Status"><Select value={status} onChange={(e) => setStatus(e.target.value)}>
        <option value="">Semua</option><option value="Open">Dibuka</option><option value="FieldVerification">Pengesahan lapangan</option><option value="PendingClosure">Menunggu penutupan</option><option value="Closed">Ditutup</option>
      </Select></Field></div>
      <DataState loading={loading} error={error} onRetry={reload} empty={data?.length === 0} emptyText="Tiada kes. Kes dibuka dari halaman amaran.">
        <Table head={['Kes', 'Amaran', 'Keutamaan', 'Status', 'Pegawai utama', 'Lawatan lapangan', 'Keputusan', 'Dibuka']}>
          {data?.map((c) => (
            <tr key={c.id} className="hover:bg-paper">
              <td><Link to={`/investigations/${c.id}`} className="underline underline-offset-2 hover:no-underline"><Ref>{c.caseNo}</Ref></Link></td>
              <td><Link to={`/alerts/${c.alertId}`} className="text-forest underline">{c.alertRef}</Link></td>
              <td><Status value={c.priority} /></td><td><Status value={c.status} /></td><td>{c.leadOfficer ?? '–'}</td>
              <td>{fmt.date(c.fieldVisitDate)}</td><td>{c.outcome ? outcomeLabel[c.outcome] : '–'}</td><td className="whitespace-nowrap">{fmt.date(c.createdAt)}</td>
            </tr>
          ))}
        </Table>
      </DataState>
    </>
  )
}

export function InvestigationDetailPage() {
  const { id } = useParams()
  const { has } = useAuth()
  const { data: c, error, loading, reload } = useLoad(() => api.get<any>(`/api/investigations/${id}`), [id])
  const act = useAction()
  const [note, setNote] = useState('')
  const [modal, setModal] = useState<'' | 'close' | 'evidence' | 'update'>('')
  const run = async (fn: () => Promise<unknown>) => { if ((await act.run(async () => { await fn(); return true })) === true) { setModal(''); setNote(''); reload() } }
  const closed = c?.status === 'Closed'
  return (
    <DataState loading={loading} error={error} onRetry={reload}>
      {c && (
        <>
          <PageHeader title={`Kes ${c.caseNo}`} sub={<span className="flex flex-wrap items-center gap-2"><Status value={c.status} /> Amaran <Link className="text-forest underline" to={`/alerts/${c.alert.id}`}>{c.alert.referenceNo}</Link> <Status value={c.alert.priority} /></span>}
            actions={!closed && <>
              <Button variant="secondary" onClick={() => setModal('update')}>Kemas kini kes</Button>
              <Button variant="secondary" onClick={() => setModal('evidence')}>Tambah bukti</Button>
              {has('Supervisor', 'Admin') && <Button onClick={() => setModal('close')}>Tutup kes</Button>}
            </>} />
          <ErrorBox error={act.error} />
          <div className="grid gap-5 lg:grid-cols-[minmax(0,1fr)_380px]">
            <div className="space-y-4">
              <Panel title="Catatan siasatan">
                {c.notes.length === 0 && <p className="text-sm text-ink-soft">Belum ada catatan.</p>}
                <ol className="space-y-3 text-sm">{c.notes.map((n: any, i: number) => <li key={i} className="border-l-2 border-line pl-3"><p className="text-xs text-ink-soft">{n.authorName} · {fmt.dateTime(n.createdAt)}</p><p className="whitespace-pre-wrap">{n.text}</p></li>)}</ol>
                {!closed && (
                  <form className="mt-4 space-y-2 border-t border-line pt-4" onSubmit={(e) => { e.preventDefault(); run(() => api.post(`/api/investigations/${id}/notes`, { text: note })) }}>
                    <Field label="Catatan baharu"><Textarea required value={note} onChange={(e) => setNote(e.target.value)} /></Field>
                    <Button type="submit" disabled={act.busy}>Tambah catatan</Button>
                  </form>
                )}
              </Panel>
              <Panel title="Bukti lapangan">
                {c.evidence.length === 0 ? <p className="text-sm text-ink-soft">Tiada bukti dimuat naik.</p> : (
                  <ul className="space-y-2 text-sm">{c.evidence.map((f: any) => <li key={f.id}><a className="text-forest underline" href={f.url} target="_blank" rel="noreferrer">{f.fileName}</a> <span className="text-xs text-ink-soft">{f.kind} · {fmt.bytes(f.sizeBytes)} · SHA-256 {f.sha256.slice(0, 12)}… · {fmt.dateTime(f.createdAt)}</span></li>)}</ul>
                )}
              </Panel>
            </div>
            <Panel title="Butiran kes">
              <Dl items={[
                ['Pegawai utama', c.leadOfficer?.fullName ?? '–'], ['Lawatan lapangan', fmt.date(c.fieldVisitDate)], ['Dibuka', fmt.dateTime(c.createdAt)],
                ['Penemuan', <span key="f" className="whitespace-pre-wrap">{c.findings ?? '–'}</span>], ['Keputusan', c.outcome ? outcomeLabel[c.outcome] : '–'], ['Ditutup', fmt.dateTime(c.closedAt)],
                ['Sebab amaran', c.alert.reason],
              ]} />
            </Panel>
          </div>
          <Modal title="Kemas kini kes" open={modal === 'update'} onClose={() => setModal('')}>
            <UpdateCaseForm c={c} busy={act.busy} error={act.error} onSubmit={(b) => run(() => api.patch(`/api/investigations/${id}`, b))} />
          </Modal>
          <Modal title="Tambah bukti" open={modal === 'evidence'} onClose={() => setModal('')}>
            <EvidenceForm busy={act.busy} error={act.error} onSubmit={(fd) => run(() => api.post(`/api/investigations/${id}/evidence`, fd))} />
          </Modal>
          <Modal title="Tutup kes" open={modal === 'close'} onClose={() => setModal('')}>
            <CloseForm initial={c.findings ?? ''} busy={act.busy} error={act.error} onSubmit={(b) => run(() => api.post(`/api/investigations/${id}/close`, b))} />
          </Modal>
        </>
      )}
    </DataState>
  )
}

function UpdateCaseForm({ c, busy, error, onSubmit }: { c: any; busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [f, setF] = useState({ status: c.status, fieldVisitDate: c.fieldVisitDate ?? '', findings: c.findings ?? '' })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ status: f.status, fieldVisitDate: f.fieldVisitDate || null, findings: f.findings || null }) }}>
      <Field label="Status"><Select value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}><option value="Open">Dibuka</option><option value="FieldVerification">Pengesahan lapangan</option><option value="PendingClosure">Menunggu penutupan</option></Select></Field>
      <Field label="Tarikh lawatan lapangan"><Input type="date" value={f.fieldVisitDate} onChange={(e) => setF({ ...f, fieldVisitDate: e.target.value })} /></Field>
      <Field label="Penemuan"><Textarea rows={4} value={f.findings} onChange={(e) => setF({ ...f, findings: e.target.value })} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>Simpan</Button>
    </form>
  )
}

function EvidenceForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (fd: FormData) => void }) {
  const [kind, setKind] = useState('FieldPhoto')
  const [file, setFile] = useState<File | null>(null)
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (!file) return; const fd = new FormData(); fd.append('kind', kind); fd.append('file', file); onSubmit(fd) }}>
      <Field label="Jenis"><Select value={kind} onChange={(e) => setKind(e.target.value)}><option value="FieldPhoto">Foto lapangan</option><option value="Report">Laporan</option><option value="Other">Lain-lain</option></Select></Field>
      <Field label="Fail" hint="PDF, PNG atau JPEG, maksimum 50 MB. Cincangan SHA-256 direkod untuk integriti."><Input type="file" required accept=".pdf,.png,.jpg,.jpeg" onChange={(e) => setFile(e.target.files?.[0] ?? null)} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || !file}>Muat naik</Button>
    </form>
  )
}

function CloseForm({ initial, busy, error, onSubmit }: { initial: string; busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [outcome, setOutcome] = useState('ConfirmedUnauthorizedClearing')
  const [findings, setFindings] = useState(initial)
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ outcome, findings }) }}>
      <Field label="Keputusan"><Select value={outcome} onChange={(e) => setOutcome(e.target.value)}>{Object.entries(outcomeLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
      <Field label="Penemuan (wajib)"><Textarea required rows={5} value={findings} onChange={(e) => setFindings(e.target.value)} /></Field>
      <p className="text-xs text-ink-soft">Menutup kes akan menyelesaikan amaran. Keputusan "Pengesanan palsu" atau "Aktiviti yang dibenarkan" menandakan amaran sebagai ditolak.</p>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>Tutup kes</Button>
    </form>
  )
}
