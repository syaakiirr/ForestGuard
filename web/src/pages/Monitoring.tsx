import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, fmt, type FC, type Geo } from '../api'
import { useAuth } from '../auth'
import { DrawMap, MapView, styles } from '../map'
import { Button, DataState, Dl, ErrorBox, Field, Input, Modal, PageHeader, Panel, Ref, Select, Status, Table, statusLabel, useAction, useLoad } from '../ui'

const legend: [string, string][] = [['#1f4d3a', 'Selesai'], ['#b07a1f', 'Menunggu imej (awan / tiada imej baharu)'], ['#9aa3a0', 'Belum diproses'], ['#a63a17', 'Gagal'], ['#4a6fa5', 'Dalam giliran / diproses']]

export function MonitoringPage() {
  const { has } = useAuth()
  const coverage = useLoad(() => api.get<FC & { summary: Record<string, number>; total: number }>('/api/monitoring/coverage'))
  const [jobStatus, setJobStatus] = useState('')
  const jobs = useLoad(() => api.get<any[]>(`/api/monitoring/jobs${jobStatus ? `?status=${jobStatus}` : ''}`), [jobStatus])
  const act = useAction()
  const [tile, setTile] = useState<any>(null)
  const [custom, setCustom] = useState(false)
  const [msg, setMsg] = useState('')
  const refresh = () => { coverage.reload(); jobs.reload() }
  const queue = async (body: object) => {
    const r = await act.run(() => api.post<{ created: number; skippedDuplicates: number }>('/api/monitoring/jobs', { allTiles: false, ...body }))
    if (r) { setMsg(`${r.created} job dimasukkan ke giliran${r.skippedDuplicates ? `, ${r.skippedDuplicates} pendua dilangkau` : ''}.`); setTile(null); setCustom(false); refresh() }
  }

  return (
    <>
      <PageHeader title="Imej satelit & job pemprosesan" sub="Pahang dibahagi kepada tile 0.1°. Setiap job membandingkan komposit Sentinel-2 L2A sebelum dan selepas untuk satu tile."
        actions={<>
          <Button variant="secondary" onClick={() => setCustom(true)}>Proses kawasan tersuai</Button>
          {has('Admin') && <Button variant="secondary" disabled={act.busy} onClick={() => { if (confirm(`Masukkan job untuk semua ${coverage.data?.total ?? ''} tile? Ini memuat turun imej untuk seluruh negeri dan mengambil masa berjam-jam.`)) queue({ allTiles: true }) }}>Giliran semua tile</Button>}
          <Button variant="ghost" onClick={refresh}>Muat semula</Button>
        </>} />
      {msg && <p className="mb-3 rounded bg-forest-soft px-3 py-2 text-sm text-forest" role="status">{msg}</p>}
      <ErrorBox error={act.error} />
      <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_320px]">
        <MapView label="Peta liputan tile pemantauan" height="min(60vh, 600px)"
          layers={[{ id: 'tiles', data: coverage.data, style: styles.tile, onClick: setTile,
            popup: (p: any) => `<b>${p.code}</b><br>${statusLabel(p.lastStatus)}${p.lastProcessedAt ? `<br>Diproses ${fmt.date(p.lastProcessedAt)}` : ''}` }]} />
        <div className="space-y-4">
          <Panel title="Liputan">
            <DataState loading={coverage.loading} error={coverage.error} onRetry={coverage.reload}>
              <ul className="space-y-1.5 text-sm">
                {legend.map(([c, l]) => <li key={l} className="flex items-center gap-2"><span aria-hidden="true" className="inline-block size-3 rounded-sm border border-black/20" style={{ background: c }} />{l}</li>)}
              </ul>
              <p className="mt-3 border-t border-line pt-3 text-sm">{coverage.data?.total} tile aktif.{' '}
                {Object.entries(coverage.data?.summary ?? {}).map(([k, v]) => `${statusLabel(k)}: ${v}`).join(' · ')}</p>
            </DataState>
          </Panel>
          <Panel title="Tile dipilih">
            {!tile ? <p className="text-sm text-ink-soft">Klik tile di peta untuk melihat status dan memasukkan job.</p> : (
              <div className="space-y-3 text-sm">
                <Dl items={[['Kod', <Ref key="c">{tile.code}</Ref>], ['Status', <Status key="s" value={tile.lastStatus} />], ['Diproses', fmt.dateTime(tile.lastProcessedAt)], ['Perbandingan hingga', fmt.date(tile.lastComparisonEnd)], ['Piksel sah', tile.lastValidFraction != null ? `${Math.round(tile.lastValidFraction * 100)}%` : '–']]} />
                <Button disabled={act.busy || tile.pending} onClick={() => queue({ tileId: tile.id })}>{tile.pending ? 'Sudah dalam giliran' : 'Proses tile ini (90 hari terkini)'}</Button>
              </div>
            )}
          </Panel>
        </div>
      </div>

      <h2 className="mt-8 mb-3 text-base font-semibold">Job pemprosesan</h2>
      <div className="mb-3 w-52"><Field label="Status"><Select value={jobStatus} onChange={(e) => setJobStatus(e.target.value)}>
        <option value="">Semua</option>{['Queued', 'Running', 'Completed', 'InsufficientImagery', 'NoScenes', 'Failed', 'Cancelled'].map((s) => <option key={s} value={s}>{statusLabel(s)}</option>)}
      </Select></Field></div>
      <DataState loading={jobs.loading} error={jobs.error} onRetry={jobs.reload} empty={jobs.data?.length === 0} emptyText="Belum ada job. Pilih tile di peta atau proses kawasan tersuai. Worker Python mesti berjalan untuk memproses giliran.">
        <Table head={['Job', 'Tile', 'Status', 'Garis dasar', 'Perbandingan', 'Perubahan', 'Amaran', 'Dicipta', 'Mesej']}>
          {jobs.data?.map((j) => (
            <tr key={j.id} className="hover:bg-paper">
              <td><Link className="underline underline-offset-2 hover:no-underline" to={`/monitoring/jobs/${j.id}`}><Ref>{j.id.slice(0, 8)}</Ref></Link></td>
              <td>{j.tileCode ?? 'tersuai'}</td><td><Status value={j.status} /></td>
              <td className="whitespace-nowrap">{fmt.date(j.beforeStart)} – {fmt.date(j.beforeEnd)}</td>
              <td className="whitespace-nowrap">{fmt.date(j.afterStart)} – {fmt.date(j.afterEnd)}</td>
              <td>{j.changes}</td><td>{j.alerts}</td><td className="whitespace-nowrap">{fmt.dateTime(j.createdAt)}</td>
              <td className="max-w-64 truncate text-ink-soft" title={j.error ?? j.message ?? ''}>{j.error ? j.error.split('\n')[0] : j.message ?? '–'}</td>
            </tr>
          ))}
        </Table>
      </DataState>

      <Modal title="Proses kawasan tersuai" open={custom} onClose={() => setCustom(false)}>
        <CustomJobForm busy={act.busy} error={act.error} onSubmit={queue} />
      </Modal>
    </>
  )
}

function CustomJobForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (b: object) => void }) {
  const y = new Date().getFullYear()
  const [geom, setGeom] = useState<Geo | null>(null)
  const [f, setF] = useState({ beforeStart: `${y - 2}-04-01`, beforeEnd: `${y - 2}-09-30`, afterStart: `${y - 1}-04-01`, afterEnd: `${y - 1}-09-30`, maxScenes: '12', mmuHa: '0.5' })
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit({ area: geom, beforeStart: f.beforeStart, beforeEnd: f.beforeEnd, afterStart: f.afterStart, afterEnd: f.afterEnd, parameters: { maxScenes: Number(f.maxScenes), mmuHa: Number(f.mmuHa) } }) }}>
      <DrawMap value={geom} onChange={setGeom} height="300px" label="Peta untuk memilih kawasan pemprosesan" />
      <p className="text-xs text-ink-soft">Lukis segi empat, maksimum 0.3° × 0.3°. Guna musim yang sama untuk kedua-dua tempoh supaya perubahan fenologi dan monsun tidak dikira sebagai kehilangan hutan.</p>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Garis dasar mula"><Input type="date" required value={f.beforeStart} onChange={set('beforeStart')} /></Field>
        <Field label="Garis dasar tamat"><Input type="date" required value={f.beforeEnd} onChange={set('beforeEnd')} /></Field>
        <Field label="Perbandingan mula"><Input type="date" required value={f.afterStart} onChange={set('afterStart')} /></Field>
        <Field label="Perbandingan tamat"><Input type="date" required value={f.afterEnd} onChange={set('afterEnd')} /></Field>
        <Field label="Maks. imej setiap tempoh" hint="Imej paling kurang awan dipilih."><Input type="number" min={2} max={40} value={f.maxScenes} onChange={set('maxScenes')} /></Field>
        <Field label="Unit pemetaan minimum (ha)"><Input type="number" min={0.1} step={0.1} value={f.mmuHa} onChange={set('mmuHa')} /></Field>
      </div>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || !geom}>Masukkan ke giliran</Button>
    </form>
  )
}

export function JobDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const { data: j, error, loading, reload } = useLoad(() => api.get<any>(`/api/monitoring/jobs/${id}`), [id])
  const changes = useLoad(() => api.get<FC>(`/api/change-detections?jobId=${id}`), [id])
  const act = useAction()
  return (
    <DataState loading={loading} error={error} onRetry={reload}>
      {j && (
        <>
          <PageHeader title={`Job ${j.id.slice(0, 8)}`} sub={<span className="flex items-center gap-2"><Status value={j.status} />{j.tileCode ? `Tile ${j.tileCode}` : 'Kawasan tersuai'}</span>}
            actions={['Queued', 'Running'].includes(j.status) && <Button variant="secondary" disabled={act.busy} onClick={async () => { if (await act.run(() => api.post(`/api/monitoring/jobs/${id}/cancel`).then(() => true))) reload() }}>Batalkan job</Button>} />
          <ErrorBox error={act.error} />
          {j.error && <pre className="mb-4 max-h-48 overflow-auto rounded border border-rust/40 bg-rust-soft p-3 text-xs whitespace-pre-wrap text-rust">{j.error}</pre>}
          <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_380px]">
            <div className="min-w-0 space-y-4">
              <MapView label="Peta kawasan job dan perubahan dikesan" height="min(50vh, 480px)" fitTo={j.area}
                layers={[
                  { id: 'area', data: { type: 'FeatureCollection', features: [{ type: 'Feature', geometry: j.area, properties: {} }] }, style: () => ({ color: '#45505a', weight: 1, fill: false, dashArray: '4 4' }) },
                  { id: 'changes', data: changes.data, style: styles.change, popup: (p: any) => `${fmt.ha(p.areaHa)} · ${statusLabel(p.permitMatch)}`, onClick: (p: any) => p.alertId && nav(`/alerts/${p.alertId}`) },
                ]} />
              {j.overviewUrl && <img src={j.overviewUrl} alt="Komposit sebelum, selepas dan kehilangan hutan dikesan bagi keseluruhan kawasan job" width={3360} height={1110} className="h-auto w-full rounded border border-line" />}
            </div>
            <div className="space-y-4">
              <Panel title="Ringkasan">
                <Dl items={[
                  ['Garis dasar', `${fmt.date(j.beforeStart)} – ${fmt.date(j.beforeEnd)}`], ['Perbandingan', `${fmt.date(j.afterStart)} – ${fmt.date(j.afterEnd)}`],
                  ['Percubaan', `${j.attempts}/${j.maxAttempts}`], ['Worker', j.claimedBy ?? '–'], ['Mula', fmt.dateTime(j.startedAt)], ['Tamat', fmt.dateTime(j.finishedAt)], ['Mesej', j.message ?? '–'],
                  ...(j.stats ? [
                    ['Piksel sah (sebelum/selepas)', `${Math.round((j.stats.valid_before ?? 0) * 100)}% / ${Math.round((j.stats.valid_after ?? 0) * 100)}%`],
                    ['Hutan dalam garis dasar', j.stats.forest_fraction_of_valid != null ? `${Math.round(j.stats.forest_fraction_of_valid * 100)}%` : '–'],
                    ['Kehilangan dikesan', fmt.ha(j.stats.loss_ha)], ['Masa proses', j.stats.seconds ? `${j.stats.seconds} s` : '–'],
                  ] as [string, string][] : []),
                ]} />
              </Panel>
              {j.provenance && <Panel title="Provenans"><pre className="max-h-64 overflow-auto font-mono text-[11px] whitespace-pre-wrap">{JSON.stringify(j.provenance, null, 2)}</pre></Panel>}
              {j.files.length > 0 && <Panel title="Produk"><ul className="space-y-1 text-sm">{j.files.map((f: any) => <li key={f.fileName}><a className="text-forest underline" href={f.url}>{f.fileName}</a> <span className="text-xs text-ink-soft">{fmt.bytes(f.sizeBytes)}</span></li>)}</ul></Panel>}
              <Panel title={`Imej (${j.scenes.length})`}>
                <ul className="max-h-56 space-y-1 overflow-y-auto font-mono text-[11px] text-ink-soft">{j.scenes.map((s: any) => <li key={s.period + s.id}>{s.period === 'before' ? 'sebelum' : 'selepas'} · {s.acquiredAt.slice(0, 10)} · awan {s.cloudCover?.toFixed(0)}% · {s.mgrsTile}</li>)}</ul>
              </Panel>
            </div>
          </div>
        </>
      )}
    </DataState>
  )
}
