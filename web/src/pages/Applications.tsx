import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, fmt, type FC, type Geo } from '../api'
import { useAuth } from '../auth'
import { DrawMap, MapView, styles } from '../map'
import { Button, DataState, Dl, ErrorBox, Field, Input, Modal, PageHeader, Panel, Ref, Select, Status, Table, Textarea, useAction, useLoad } from '../ui'

interface AppRow { id: string; referenceNo: string; permitType: string; status: string; companyName: string; locationDescription: string; requestedStart: string; requestedEnd: string; submittedAt?: string; updatedAt: string; areaHa?: number }

const PERMIT_TYPES: [string, string][] = [['Logging', 'Lesen pembalakan'], ['ForestPlantationClearing', 'Pembersihan ladang hutan'], ['SalvageLogging', 'Pembalakan penyelamatan'], ['LandDevelopment', 'Pembangunan tanah (penebangan)']]
const typeLabel = (t: string) => PERMIT_TYPES.find(([k]) => k === t)?.[1] ?? t
const DOC_TYPES: [string, string][] = [['ApplicationForm', 'Borang permohonan'], ['SitePlan', 'Pelan tapak'], ['CompanyRegistration', 'Sijil pendaftaran syarikat'], ['EnvironmentalAssessment', 'Laporan EIA'], ['LandOwnerConsent', 'Persetujuan pemilik tanah'], ['Other', 'Lain-lain']]
const docLabel = (t: string) => DOC_TYPES.find(([k]) => k === t)?.[1] ?? t

export function ApplicationsPage() {
  const { isStaff, has } = useAuth()
  const [status, setStatus] = useState(isStaff ? 'Submitted' : '')
  const [q, setQ] = useState('')
  const { data, error, loading, reload } = useLoad(() => api.get<AppRow[]>(`/api/permit-applications?${new URLSearchParams({ ...(status && { status }), ...(q && { q }) })}`), [status])
  return (
    <>
      <PageHeader title={isStaff ? 'Permohonan permit' : 'Permohonan saya'}
        sub={isStaff ? 'Semak permohonan, minta maklumat tambahan, luluskan atau tolak.' : 'Sediakan permohonan, lukis kawasan cadangan dan muat naik dokumen.'}
        actions={has('Applicant', 'TeamLeader') && <Link to="/applications/new" className="inline-flex min-h-11 items-center rounded bg-forest px-4 text-sm font-medium text-white hover:bg-[#163a2b]">Mohon permit baharu</Link>} />
      <form className="mb-4 flex flex-wrap items-end gap-3" onSubmit={(e) => { e.preventDefault(); reload() }}>
        <div className="w-52"><Field label="Status"><Select value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">Semua</option>
          {['Draft', 'Submitted', 'UnderReview', 'InformationRequested', 'Approved', 'Rejected', 'Withdrawn'].map((s) => <option key={s} value={s}>{s === 'Draft' ? 'Draf' : s === 'Submitted' ? 'Dihantar' : s === 'UnderReview' ? 'Dalam semakan' : s === 'InformationRequested' ? 'Maklumat diminta' : s === 'Approved' ? 'Diluluskan' : s === 'Rejected' ? 'Ditolak' : 'Ditarik balik'}</option>)}
        </Select></Field></div>
        <div className="w-64"><Field label="Cari"><Input placeholder="No. rujukan, syarikat, lokasi" value={q} onChange={(e) => setQ(e.target.value)} /></Field></div>
        <Button variant="secondary" type="submit">Tapis</Button>
      </form>
      <DataState loading={loading} error={error} onRetry={reload} empty={data?.length === 0}
        emptyText={isStaff ? 'Tiada permohonan dengan status ini.' : 'Belum ada permohonan. Mulakan dengan "Mohon permit baharu".'}>
        <Table head={['Rujukan', 'Syarikat', 'Jenis', 'Lokasi', 'Keluasan', 'Tempoh dipohon', 'Status', 'Kemas kini']}>
          {data?.map((a) => (
            <tr key={a.id} className="hover:bg-paper">
              <td><Link to={`/applications/${a.id}`} className="text-forest underline underline-offset-2 hover:no-underline"><Ref>{a.referenceNo}</Ref></Link></td>
              <td>{a.companyName}</td><td>{typeLabel(a.permitType)}</td><td className="max-w-56 truncate">{a.locationDescription}</td>
              <td className="whitespace-nowrap">{fmt.ha(a.areaHa)}</td>
              <td className="whitespace-nowrap">{fmt.date(a.requestedStart)} – {fmt.date(a.requestedEnd)}</td>
              <td><Status value={a.status} /></td><td className="whitespace-nowrap">{fmt.date(a.updatedAt)}</td>
            </tr>
          ))}
        </Table>
      </DataState>
    </>
  )
}

function useReferenceLayers() {
  const state = useLoad(() => api.get<FC>('/api/state-boundary'))
  const permits = useLoad(() => api.get<FC>('/api/permits/map'))
  const zones = useLoad(() => api.get<FC>('/api/forest-zones'))
  return [
    { id: 'state', data: state.data, style: () => styles.state },
    { id: 'zones', data: zones.data, style: styles.zone, popup: (p: any) => `<b>${p.name}</b><br>${p.category}${p.isProtected ? '<br>Zon dilindungi' : ''}` },
    { id: 'permits', data: permits.data, style: styles.permit, popup: (p: any) => `<b>${p.permitNo}</b><br>${p.holderName}<br>${p.status}` },
  ]
}

export function ApplicationEditPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const layers = useReferenceLayers()
  const existing = useLoad(() => (id ? api.get<any>(`/api/permit-applications/${id}`) : Promise.resolve(null)), [id])
  const [f, setF] = useState({ permitType: 'Logging', activityDescription: '', locationDescription: '', requestedStart: '', requestedEnd: '', changeNote: '' })
  const [geom, setGeom] = useState<Geo | null>(null)
  const [ready, setReady] = useState(!id)
  const [check, setCheck] = useState<{ areaHa?: number; warnings: string[]; errors: string[]; checking: boolean }>({ warnings: [], errors: [], checking: false })
  const a = useAction()

  useEffect(() => {
    const d = existing.data
    if (!d) return
    setF({ permitType: d.permitType, activityDescription: d.activityDescription, locationDescription: d.locationDescription, requestedStart: d.requestedStart, requestedEnd: d.requestedEnd, changeNote: '' })
    setGeom(d.versions[0]?.geometry ?? null)
    setReady(true)
  }, [existing.data])

  // Live server-side geometry validation (area, Pahang boundary, protected zones, overlaps).
  useEffect(() => {
    if (!geom) { setCheck({ warnings: [], errors: [], checking: false }); return }
    setCheck((c) => ({ ...c, checking: true }))
    const t = setTimeout(() => {
      api.post<{ areaHa: number; warnings: string[] }>(`/api/permit-applications/validate-geometry${id ? `?applicationId=${id}` : ''}`, geom)
        .then((r) => setCheck({ areaHa: r.areaHa, warnings: r.warnings, errors: [], checking: false }))
        .catch((e) => setCheck({ warnings: [], errors: e.errors?.length ? e.errors : [e.message], checking: false }))
    }, 500)
    return () => clearTimeout(t)
  }, [geom, id])

  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const body = { ...f, geometry: geom }
    const r = await a.run(() => (id ? api.put<{ id: string }>(`/api/permit-applications/${id}`, body) : api.post<{ id: string }>('/api/permit-applications', body)))
    if (r) nav(`/applications/${r.id ?? id}`)
  }

  if (id && !ready) return <DataState loading={existing.loading} error={existing.error} onRetry={existing.reload}>{null}</DataState>
  return (
    <>
      <PageHeader title={id ? `Kemas kini permohonan ${existing.data?.referenceNo ?? ''}` : 'Permohonan permit baharu'}
        sub="Lukis sempadan kawasan cadangan. Sempadan ini hanya cadangan; sempadan sah ditetapkan semasa kelulusan." />
      <form onSubmit={submit} className="grid gap-5 lg:grid-cols-[minmax(0,1fr)_360px]">
        <div className="min-w-0">
          <DrawMap value={geom} onChange={setGeom} layers={layers} height="min(62vh, 620px)" label="Peta untuk melukis kawasan cadangan" />
          <p className="mt-2 text-xs text-ink-soft">Guna alat poligon atau segi empat di kiri atas peta. Sempadan hijau ialah permit sedia ada; kuning ialah zon dilindungi; garis putus ialah sempadan negeri.</p>
        </div>
        <div className="space-y-4">
          <Panel title="Kawasan dilukis">
            {!geom && <p className="text-sm text-ink-soft">Belum ada poligon.</p>}
            {geom && check.checking && <p className="text-sm text-ink-soft" role="status">Menyemak geometri…</p>}
            {geom && !check.checking && check.errors.length === 0 && (
              <p className="text-sm">Keluasan: <b>{fmt.ha(check.areaHa)}</b></p>
            )}
            {check.errors.length > 0 && <ul className="mt-1 list-disc pl-5 text-sm text-rust">{check.errors.map((x) => <li key={x}>{x}</li>)}</ul>}
            {check.warnings.length > 0 && <ul className="mt-2 list-disc pl-5 text-sm text-amber">{check.warnings.map((x) => <li key={x}>{x}</li>)}</ul>}
          </Panel>
          <Field label="Jenis permit"><Select value={f.permitType} onChange={set('permitType')}>{PERMIT_TYPES.map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Huraian aktiviti"><Textarea required value={f.activityDescription} onChange={set('activityDescription')} /></Field>
          <Field label="Lokasi (mukim, daerah, kompartmen)"><Input required value={f.locationDescription} onChange={set('locationDescription')} /></Field>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Mula dipohon"><Input type="date" required value={f.requestedStart} onChange={set('requestedStart')} /></Field>
            <Field label="Tamat dipohon"><Input type="date" required value={f.requestedEnd} onChange={set('requestedEnd')} /></Field>
          </div>
          {id && <Field label="Nota perubahan" hint="Direkod dalam sejarah versi sempadan."><Input value={f.changeNote} onChange={set('changeNote')} /></Field>}
          <ErrorBox error={a.error} />
          <div className="flex gap-2">
            <Button type="submit" disabled={a.busy || check.errors.length > 0 || check.checking}>{a.busy ? 'Menyimpan…' : 'Simpan draf'}</Button>
            <Button type="button" variant="secondary" onClick={() => nav(id ? `/applications/${id}` : '/applications')}>Batal</Button>
          </div>
        </div>
      </form>
    </>
  )
}

export function ApplicationDetailPage() {
  const { id } = useParams()
  const { isStaff, has, user } = useAuth()
  const { data: d, error, loading, reload } = useLoad(() => api.get<any>(`/api/permit-applications/${id}`), [id])
  const act = useAction()
  const [modal, setModal] = useState<'' | 'info' | 'reject' | 'approve' | 'upload'>('')
  const [comment, setComment] = useState('')
  const [shownVersion, setShownVersion] = useState<number | null>(null)

  const run = async (fn: () => Promise<unknown>) => { if ((await act.run(async () => { await fn(); return true })) === true) { setModal(''); setComment(''); reload() } }

  return (
    <DataState loading={loading} error={error} onRetry={reload}>
      {d && (() => {
        const editable = !isStaff && d.company.id === user?.companyId && ['Draft', 'InformationRequested'].includes(d.status)
        const version = d.versions.find((v: any) => v.version === (shownVersion ?? d.currentVersion)) ?? d.versions[0]
        return (
          <>
            <PageHeader title={`Permohonan ${d.referenceNo}`}
              sub={<span className="flex flex-wrap items-center gap-2"><Status value={d.status} /> {d.company.name} <Status value={d.company.status} /></span>}
              actions={<>
                {editable && <Link to={`/applications/${id}/edit`} className="inline-flex min-h-11 items-center rounded border border-line bg-panel px-4 text-sm font-medium hover:bg-paper">Kemas kini & lukis semula</Link>}
                {editable && <Button onClick={() => run(() => api.post(`/api/permit-applications/${id}/submit`, { comment: null }))} disabled={act.busy}>{d.status === 'InformationRequested' ? 'Hantar semula' : 'Hantar untuk semakan'}</Button>}
                {isStaff && d.status === 'Submitted' && <Button onClick={() => run(() => api.post(`/api/permit-applications/${id}/start-review`))} disabled={act.busy}>Mula semak</Button>}
                {isStaff && ['Submitted', 'UnderReview'].includes(d.status) && <Button variant="secondary" onClick={() => setModal('info')}>Minta maklumat</Button>}
                {has('Supervisor', 'Admin') && ['Submitted', 'UnderReview'].includes(d.status) && <>
                  <Button variant="secondary" onClick={() => setModal('reject')}>Tolak</Button>
                  <Button onClick={() => setModal('approve')}>Luluskan permit</Button>
                </>}
              </>} />
            <ErrorBox error={act.error} />
            {d.permit && <p className="mb-4 rounded border border-forest/30 bg-forest-soft px-3 py-2 text-sm text-forest">Permit dikeluarkan: <Link className="underline" to={`/permits/${d.permit.id}`}><Ref>{d.permit.permitNo}</Ref></Link></p>}
            <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_400px]">
              <div className="min-w-0 space-y-3">
                <MapView label="Peta kawasan cadangan" height="min(55vh, 520px)" fitTo={version?.geometry}
                  layers={[{ id: `v${version?.version}`, data: version ? { type: 'FeatureCollection', features: [{ type: 'Feature', geometry: version.geometry, properties: {} }] } : null, style: () => styles.draft }]} />
                {d.versions.length > 1 && (
                  <div className="flex flex-wrap items-center gap-2 text-sm">
                    <span className="text-ink-soft">Versi sempadan cadangan:</span>
                    {d.versions.map((v: any) => (
                      <button key={v.version} onClick={() => setShownVersion(v.version)} aria-pressed={version?.version === v.version}
                        className={`min-h-11 rounded border px-3 ${version?.version === v.version ? 'border-forest bg-forest-soft text-forest' : 'border-line bg-panel hover:bg-paper'}`}>
                        v{v.version} · {fmt.ha(v.areaHa)}
                      </button>
                    ))}
                  </div>
                )}
              </div>
              <div className="space-y-4">
                <Panel title="Butiran">
                  <Dl items={[
                    ['Jenis', typeLabel(d.permitType)], ['Aktiviti', d.activityDescription], ['Lokasi', d.locationDescription],
                    ['Tempoh dipohon', `${fmt.date(d.requestedStart)} – ${fmt.date(d.requestedEnd)}`], ['Keluasan (v' + (version?.version ?? '–') + ')', fmt.ha(version?.areaHa)],
                    ['No. SSM', d.company.registrationNo], ['Dihantar', fmt.dateTime(d.submittedAt)],
                  ]} />
                </Panel>
                <Panel title="Dokumen" actions={editable && <Button variant="ghost" className="min-h-9" onClick={() => setModal('upload')}>Muat naik</Button>}>
                  {d.documents.length === 0 ? <p className="text-sm text-ink-soft">Tiada dokumen. Borang permohonan dan pelan tapak diperlukan sebelum dihantar.</p> : (
                    <ul className="space-y-2 text-sm">
                      {d.documents.map((doc: any) => (
                        <li key={doc.id} className="flex items-start justify-between gap-2">
                          <span className="min-w-0"><a href={doc.url} target="_blank" rel="noreferrer" className="break-all text-forest underline underline-offset-2 hover:no-underline">{doc.fileName}</a>
                            <span className="block text-xs text-ink-soft">{docLabel(doc.documentType)} · {fmt.bytes(doc.sizeBytes)} · SHA-256 {doc.sha256.slice(0, 12)}…</span></span>
                          {editable && <button className="min-h-11 shrink-0 px-2 text-xs text-rust underline hover:no-underline" onClick={() => run(() => api.del(`/api/permit-applications/${id}/documents/${doc.id}`))}>Buang</button>}
                        </li>
                      ))}
                    </ul>
                  )}
                </Panel>
                <Panel title="Sejarah semakan">
                  {d.reviews.length === 0 ? <p className="text-sm text-ink-soft">Belum dihantar.</p> : (
                    <ol className="space-y-3 text-sm">
                      {d.reviews.map((r: any, i: number) => (
                        <li key={i} className="border-l-2 border-line pl-3">
                          <p><b>{reviewLabel[r.action] ?? r.action}</b> · {r.actorName} · v{r.version}</p>
                          <p className="text-xs text-ink-soft">{fmt.dateTime(r.createdAt)}</p>
                          {r.comment && <p className="mt-1 whitespace-pre-wrap">{r.comment}</p>}
                        </li>
                      ))}
                    </ol>
                  )}
                </Panel>
                {!isStaff && !['Approved', 'Rejected', 'Withdrawn'].includes(d.status) && (
                  <button className="min-h-11 text-sm text-rust underline hover:no-underline" onClick={() => { if (confirm('Tarik balik permohonan ini? Tindakan ini tidak boleh dibatalkan.')) run(() => api.post(`/api/permit-applications/${id}/withdraw`, { comment: null })) }}>Tarik balik permohonan</button>
                )}
              </div>
            </div>

            <Modal title={modal === 'info' ? 'Minta maklumat tambahan' : 'Tolak permohonan'} open={modal === 'info' || modal === 'reject'} onClose={() => setModal('')}>
              <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); run(() => api.post(`/api/permit-applications/${id}/${modal === 'info' ? 'request-information' : 'reject'}`, { comment })) }}>
                <Field label={modal === 'info' ? 'Maklumat yang diperlukan' : 'Sebab penolakan'}><Textarea required rows={4} value={comment} onChange={(e) => setComment(e.target.value)} /></Field>
                <ErrorBox error={act.error} />
                <Button type="submit" variant={modal === 'reject' ? 'danger' : 'primary'} disabled={act.busy}>{modal === 'info' ? 'Hantar permintaan' : 'Tolak permohonan'}</Button>
              </form>
            </Modal>
            <Modal title="Luluskan dan keluarkan permit" open={modal === 'approve'} onClose={() => setModal('')}>
              <ApproveForm app={d} busy={act.busy} error={act.error} onSubmit={(body) => run(() => api.post(`/api/permit-applications/${id}/approve`, body))} />
            </Modal>
            <Modal title="Muat naik dokumen" open={modal === 'upload'} onClose={() => setModal('')}>
              <UploadForm busy={act.busy} error={act.error} onSubmit={(fd) => run(() => api.post(`/api/permit-applications/${id}/documents`, fd))} />
            </Modal>
          </>
        )
      })()}
    </DataState>
  )
}

const reviewLabel: Record<string, string> = {
  Submitted: 'Dihantar', Resubmitted: 'Dihantar semula', ReviewStarted: 'Semakan dimulakan', InformationRequested: 'Maklumat diminta',
  Approved: 'Diluluskan', Rejected: 'Ditolak', Withdrawn: 'Ditarik balik',
}

function ApproveForm({ app, busy, error, onSubmit }: { app: any; busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [f, setF] = useState({ permitNo: '', approvalAuthority: 'Jabatan Perhutanan Negeri Pahang', validFrom: app.requestedStart, validTo: app.requestedEnd, conditions: '', comment: '' })
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ ...f, permitNo: f.permitNo || null, approvedGeometry: null }) }}>
      {app.company.status !== 'Verified' && <p className="rounded bg-amber-soft px-3 py-2 text-sm text-amber">Syarikat belum disahkan. Sahkan syarikat di halaman Syarikat sebelum meluluskan.</p>}
      <p className="text-sm text-ink-soft">Sempadan sah akan disalin daripada versi cadangan terkini (v{app.currentVersion}, {fmt.ha(app.versions[0]?.areaHa)}). Pindaan sempadan selepas kelulusan direkod sebagai versi baharu permit.</p>
      <Field label="No. permit" hint="Kosongkan untuk jana nombor automatik."><Input value={f.permitNo} onChange={set('permitNo')} /></Field>
      <Field label="Pihak berkuasa yang meluluskan"><Input required value={f.approvalAuthority} onChange={set('approvalAuthority')} /></Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Sah dari"><Input type="date" required value={f.validFrom} onChange={set('validFrom')} /></Field>
        <Field label="Sah hingga"><Input type="date" required value={f.validTo} onChange={set('validTo')} /></Field>
      </div>
      <Field label="Syarat permit"><Textarea value={f.conditions} onChange={set('conditions')} /></Field>
      <Field label="Ulasan"><Input value={f.comment} onChange={set('comment')} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>{busy ? 'Meluluskan…' : 'Luluskan dan keluarkan permit'}</Button>
    </form>
  )
}

function UploadForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (fd: FormData) => void }) {
  const [type, setType] = useState('ApplicationForm')
  const [file, setFile] = useState<File | null>(null)
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (!file) return; const fd = new FormData(); fd.append('documentType', type); fd.append('file', file); onSubmit(fd) }}>
      <Field label="Jenis dokumen"><Select value={type} onChange={(e) => setType(e.target.value)}>{DOC_TYPES.map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
      <Field label="Fail" hint="PDF, PNG atau JPEG, maksimum 20 MB."><Input type="file" required accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" onChange={(e) => setFile(e.target.files?.[0] ?? null)} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || !file}>{busy ? 'Memuat naik…' : 'Muat naik dokumen'}</Button>
    </form>
  )
}
