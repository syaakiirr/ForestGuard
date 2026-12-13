import { useState } from 'react'
import { api, fmt, type FC } from '../api'
import { useAuth } from '../auth'
import { MapView, styles } from '../map'
import { Button, DataState, Dl, ErrorBox, Field, Input, Modal, PageHeader, Panel, Ref, Select, Status, Table, Textarea, categoryLabel, useAction, useLoad } from '../ui'

export function CompanyPage() {
  const { user } = useAuth()
  const { data: c, error, loading, reload } = useLoad(() => api.get<any>(`/api/companies/${user?.companyId}`), [user?.companyId])
  const [open, setOpen] = useState(false)
  const act = useAction()
  const isRep = c?.members.some((m: any) => m.userId === user?.id && m.isAuthorizedRepresentative)
  return (
    <DataState loading={loading} error={error} onRetry={reload}>
      {c && (
        <>
          <PageHeader title={c.name} sub={<span className="flex items-center gap-2"><Status value={c.status} /> No. SSM {c.registrationNo}</span>}
            actions={isRep && <Button variant="secondary" onClick={() => setOpen(true)}>Tambah ahli</Button>} />
          {c.status === 'PendingVerification' && <p className="mb-4 rounded bg-amber-soft px-3 py-2 text-sm text-amber">Syarikat sedang menunggu pengesahan pegawai. Permohonan boleh dihantar, tetapi permit hanya diluluskan selepas syarikat disahkan.</p>}
          <div className="grid gap-5 lg:grid-cols-2">
            <Panel title="Maklumat syarikat"><Dl items={[['Alamat', c.address], ['E-mel', c.contactEmail], ['Telefon', c.contactPhone ?? '–'], ['Didaftar', fmt.date(c.createdAt)], ['Disahkan', fmt.date(c.verifiedAt)]]} /></Panel>
            <Panel title="Ahli">
              <ul className="divide-y divide-line text-sm">{c.members.map((m: any) => (
                <li key={m.userId} className="py-2"><b>{m.fullName}</b> · {m.email}<span className="block text-xs text-ink-soft">{m.memberRole === 'Representative' ? 'Wakil sah' : m.memberRole === 'TeamLeader' ? 'Ketua pasukan' : 'Pemohon'}{!m.isActive && ' · tidak aktif'}</span></li>
              ))}</ul>
            </Panel>
          </div>
          <Modal title="Tambah ahli syarikat" open={open} onClose={() => setOpen(false)}>
            <MemberForm busy={act.busy} error={act.error} onSubmit={async (b) => { if (await act.run(() => api.post(`/api/companies/${c.id}/members`, b))) { setOpen(false); reload() } }} />
          </Modal>
        </>
      )}
    </DataState>
  )
}

function MemberForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (b: unknown) => void }) {
  const [f, setF] = useState({ fullName: '', email: '', phone: '', memberRole: 'Applicant', temporaryPassword: '' })
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit(f) }}>
      <Field label="Nama penuh"><Input required value={f.fullName} onChange={set('fullName')} /></Field>
      <Field label="E-mel"><Input type="email" required value={f.email} onChange={set('email')} /></Field>
      <Field label="Peranan"><Select value={f.memberRole} onChange={set('memberRole')}><option value="Applicant">Pemohon</option><option value="TeamLeader">Ketua pasukan</option></Select></Field>
      <Field label="Kata laluan sementara" hint="Kongsi secara peribadi. Pengguna perlu menukarnya selepas log masuk."><Input type="password" autoComplete="new-password" required minLength={10} value={f.temporaryPassword} onChange={set('temporaryPassword')} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy}>Tambah ahli</Button>
    </form>
  )
}

export function CompaniesPage() {
  const [status, setStatus] = useState('PendingVerification')
  const { data, error, loading, reload } = useLoad(() => api.get<any[]>(`/api/companies${status ? `?status=${status}` : ''}`), [status])
  const act = useAction()
  const decide = async (id: string, action: 'verify' | 'reject' | 'suspend') => {
    const comment = action === 'verify' ? null : prompt('Sebab:')
    if (action !== 'verify' && !comment) return
    if (await act.run(() => api.post(`/api/companies/${id}/${action}`, { comment }).then(() => true))) reload()
  }
  return (
    <>
      <PageHeader title="Syarikat" sub="Sahkan pendaftaran syarikat sebelum permit boleh diluluskan." />
      <div className="mb-4 w-56"><Field label="Status"><Select value={status} onChange={(e) => setStatus(e.target.value)}>
        <option value="">Semua</option><option value="PendingVerification">Menunggu pengesahan</option><option value="Verified">Disahkan</option><option value="Suspended">Digantung</option><option value="Rejected">Ditolak</option>
      </Select></Field></div>
      <ErrorBox error={act.error} />
      <DataState loading={loading} error={error} onRetry={reload} empty={data?.length === 0} emptyText="Tiada syarikat dengan status ini.">
        <Table head={['Syarikat', 'No. SSM', 'E-mel', 'Ahli', 'Status', 'Didaftar', 'Tindakan']}>
          {data?.map((c) => (
            <tr key={c.id}>
              <td className="font-medium">{c.name}<span className="block text-xs font-normal text-ink-soft">{c.address}</span></td>
              <td><Ref>{c.registrationNo}</Ref></td><td>{c.contactEmail}</td><td>{c.memberCount}</td><td><Status value={c.status} /></td><td>{fmt.date(c.createdAt)}</td>
              <td className="whitespace-nowrap">
                {c.status !== 'Verified' && <Button variant="ghost" className="min-h-9" disabled={act.busy} onClick={() => decide(c.id, 'verify')}>Sahkan</Button>}
                {c.status === 'PendingVerification' && <Button variant="ghost" className="min-h-9" disabled={act.busy} onClick={() => decide(c.id, 'reject')}>Tolak</Button>}
                {c.status === 'Verified' && <Button variant="ghost" className="min-h-9" disabled={act.busy} onClick={() => decide(c.id, 'suspend')}>Gantung</Button>}
              </td>
            </tr>
          ))}
        </Table>
      </DataState>
    </>
  )
}

const ROLES = ['Officer', 'Supervisor', 'Admin', 'Applicant', 'TeamLeader']
const roleLabel: Record<string, string> = { Officer: 'Pegawai', Supervisor: 'Penyelia', Admin: 'Pentadbir', Applicant: 'Pemohon', TeamLeader: 'Ketua pasukan' }

export function UsersPage() {
  const { data, error, loading, reload } = useLoad(() => api.get<any[]>('/api/users'))
  const [modal, setModal] = useState<any>(null)
  const act = useAction()
  return (
    <>
      <PageHeader title="Pengguna" sub="Akaun kakitangan dan peranan. Akaun syarikat dicipta melalui pendaftaran syarikat." actions={<Button onClick={() => setModal({})}>Cipta akaun kakitangan</Button>} />
      <DataState loading={loading} error={error} onRetry={reload} empty={data?.length === 0}>
        <Table head={['Nama', 'E-mel', 'Peranan', 'Status', 'Log masuk terakhir', '']}>
          {data?.map((u) => (
            <tr key={u.id}>
              <td>{u.fullName}</td><td>{u.email}</td><td>{u.roles.map((r: string) => roleLabel[r] ?? r).join(', ')}</td>
              <td>{u.isActive ? 'Aktif' : 'Dinyahaktif'}</td><td>{fmt.dateTime(u.lastLoginAt)}</td>
              <td><Button variant="ghost" className="min-h-9" onClick={() => setModal(u)}>Ubah</Button></td>
            </tr>
          ))}
        </Table>
      </DataState>
      <Modal title={modal?.id ? `Ubah ${modal.email}` : 'Cipta akaun kakitangan'} open={!!modal} onClose={() => setModal(null)}>
        {modal && <UserForm u={modal} busy={act.busy} error={act.error} onSubmit={async (b) => {
          const ok = await act.run(() => (modal.id ? api.put(`/api/users/${modal.id}/roles`, b) : api.post('/api/users', b)).then(() => true))
          if (ok) { setModal(null); reload() }
        }} />}
      </Modal>
    </>
  )
}

function UserForm({ u, busy, error, onSubmit }: { u: any; busy: boolean; error: any; onSubmit: (b: any) => void }) {
  const [roles, setRoles] = useState<string[]>(u.roles ?? ['Officer'])
  const [active, setActive] = useState(u.isActive ?? true)
  const [f, setF] = useState({ fullName: '', email: '', phone: '', temporaryPassword: '' })
  const toggle = (r: string) => setRoles(roles.includes(r) ? roles.filter((x) => x !== r) : [...roles, r])
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSubmit(u.id ? { roles, isActive: active } : { ...f, roles }) }}>
      {!u.id && <>
        <Field label="Nama penuh"><Input required value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
        <Field label="E-mel"><Input type="email" required value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
        <Field label="Kata laluan sementara"><Input type="password" autoComplete="new-password" required minLength={10} value={f.temporaryPassword} onChange={(e) => setF({ ...f, temporaryPassword: e.target.value })} /></Field>
      </>}
      <fieldset><legend className="mb-1 text-sm font-medium">Peranan</legend>
        <div className="flex flex-wrap gap-x-4">{ROLES.map((r) => <label key={r} className="flex min-h-11 items-center gap-2 text-sm"><input type="checkbox" className="size-4 accent-forest" checked={roles.includes(r)} onChange={() => toggle(r)} />{roleLabel[r]}</label>)}</div>
      </fieldset>
      {u.id && <label className="flex min-h-11 items-center gap-2 text-sm"><input type="checkbox" className="size-4 accent-forest" checked={active} onChange={(e) => setActive(e.target.checked)} /> Akaun aktif</label>}
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || roles.length === 0}>Simpan</Button>
    </form>
  )
}

export function AuditPage() {
  const [action, setAction] = useState('')
  const [entityType, setEntityType] = useState('')
  const { data, error, loading, reload } = useLoad(() => api.get<any[]>(`/api/audit-logs?${new URLSearchParams({ ...(action && { action }), ...(entityType && { entityType }) })}`), [action, entityType])
  return (
    <>
      <PageHeader title="Jejak audit" sub="Rekod tambah-sahaja: pangkalan data menolak sebarang pindaan atau pemadaman." />
      <div className="mb-4 flex flex-wrap gap-3">
        <div className="w-56"><Field label="Entiti"><Select value={entityType} onChange={(e) => setEntityType(e.target.value)}>
          <option value="">Semua</option>{['PermitApplication', 'Permit', 'DetectionAlert', 'InvestigationCase', 'Company', 'User', 'ProcessingJob', 'GeospatialDataset'].map((x) => <option key={x}>{x}</option>)}
        </Select></Field></div>
        <div className="w-56"><Field label="Tindakan (tepat)"><Input value={action} placeholder="cth. PermitApproved" onChange={(e) => setAction(e.target.value)} /></Field></div>
      </div>
      <DataState loading={loading} error={error} onRetry={reload} empty={data?.length === 0}>
        <Table head={['Masa', 'Pengguna', 'Tindakan', 'Entiti', 'Butiran', 'IP']}>
          {data?.map((l) => (
            <tr key={l.id}>
              <td className="whitespace-nowrap">{fmt.dateTime(l.at)}</td><td>{l.userEmail ?? 'sistem'}</td><td className="font-medium">{l.action}</td>
              <td>{l.entityType}<span className="block font-mono text-[11px] text-ink-soft">{l.entityId}</span></td>
              <td className="max-w-96"><code className="block font-mono text-[11px] break-all whitespace-pre-wrap text-ink-soft">{l.details ?? ''}</code></td><td className="text-xs">{l.ipAddress}</td>
            </tr>
          ))}
        </Table>
      </DataState>
    </>
  )
}

export function DatasetsPage() {
  const { has } = useAuth()
  const { data, error, loading, reload } = useLoad(() => api.get<any[]>('/api/datasets'))
  const zones = useLoad(() => api.get<FC>('/api/forest-zones'))
  const districts = useLoad(() => api.get<FC>('/api/forest-districts'))
  const state = useLoad(() => api.get<FC>('/api/state-boundary'))
  const [open, setOpen] = useState(false)
  const act = useAction()
  return (
    <>
      <PageHeader title="Lapisan rujukan geospatial" sub="Status sah sesuatu kawasan ditentukan oleh lapisan rasmi ini, bukan oleh piksel hijau dalam imej satelit."
        actions={has('Admin') && <Button onClick={() => setOpen(true)}>Import lapisan GeoJSON</Button>} />
      {zones.data?.features.length === 0 && (
        <p className="mb-4 rounded border border-amber/40 bg-amber-soft px-3 py-2 text-sm text-amber">
          Belum ada lapisan kategori hutan (HSK, rizab hidupan liar, taman negara). Semua perubahan akan dikelaskan "Tidak dikelaskan (jurang data)" sehingga data rasmi daripada penjaga data diimport.
        </p>
      )}
      <MapView label="Peta lapisan rujukan" height="min(45vh, 440px)" className="mb-5"
        layers={[
          { id: 'state', data: state.data, style: () => styles.state },
          { id: 'districts', data: districts.data, style: () => ({ color: '#45505a', weight: 1, fill: false }), popup: (p: any) => p.name },
          { id: 'zones', data: zones.data, style: styles.zone, popup: (p: any) => `<b>${p.name}</b><br>${categoryLabel[p.category] ?? p.category}<br>${p.dataset}${p.isAuthoritative ? '' : ' (tidak rasmi)'}` },
        ]} />
      <ErrorBox error={act.error} />
      <DataState loading={loading} error={error} onRetry={reload} empty={data?.length === 0}>
        <Table head={['Set data', 'Lapisan', 'Penjaga', 'Lesen', 'Rasmi', 'Ciri', 'Diimport', 'Aktif']}>
          {data?.map((d) => (
            <tr key={d.id}>
              <td className="font-medium">{d.name}{d.notes && <span className="block text-xs font-normal text-ink-soft">{d.notes}</span>}</td>
              <td>{d.layer}</td><td>{d.custodian}{d.sourceUrl && <a className="block text-xs text-forest underline" href={d.sourceUrl} target="_blank" rel="noreferrer">sumber</a>}</td>
              <td>{d.license ?? '–'}</td><td>{d.isAuthoritative ? 'Ya' : <span className="text-amber">Tidak</span>}</td>
              <td>{d.featureCount}{d.invalidGeometriesRepaired > 0 && <span className="block text-xs text-ink-soft">{d.invalidGeometriesRepaired} dibaiki</span>}</td>
              <td className="whitespace-nowrap">{fmt.date(d.importedAt)}</td>
              <td>{has('Admin') ? <label className="flex min-h-11 items-center gap-2"><input type="checkbox" className="size-4 accent-forest" checked={d.isActive} disabled={act.busy}
                onChange={async (e) => { if (await act.run(() => api.post(`/api/datasets/${d.id}/active?active=${e.target.checked}`).then(() => true))) { reload(); zones.reload(); state.reload() } }} /><span className="sr-only">Aktif</span></label> : d.isActive ? 'Ya' : 'Tidak'}</td>
            </tr>
          ))}
        </Table>
      </DataState>
      <Modal title="Import lapisan GeoJSON" open={open} onClose={() => setOpen(false)}>
        <ImportForm busy={act.busy} error={act.error} onSubmit={async (fd) => { if (await act.run(() => api.post('/api/datasets/import', fd).then(() => true))) { setOpen(false); reload(); zones.reload(); districts.reload(); state.reload() } }} />
      </Modal>
    </>
  )
}

function ImportForm({ busy, error, onSubmit }: { busy: boolean; error: any; onSubmit: (fd: FormData) => void }) {
  const [f, setF] = useState<Record<string, string>>({ Layer: 'ForestZone', Name: '', Custodian: '', SourceUrl: '', License: '', IsAuthoritative: 'false', Version: '1', EffectiveDate: '', Category: 'PermanentReservedForest', CategoryField: '', NameField: 'name', CodeField: '', LegalStatusField: '', ParentField: '', Notes: '' })
  const [file, setFile] = useState<File | null>(null)
  const set = (k: string) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  return (
    <form className="space-y-3" onSubmit={(e) => {
      e.preventDefault(); if (!file) return
      const fd = new FormData()
      Object.entries(f).forEach(([k, v]) => { if (v !== '' && !(k === 'Category' && f.CategoryField)) fd.append(k, v) })
      fd.append('file', file); onSubmit(fd)
    }}>
      <Field label="Fail GeoJSON (EPSG:4326)"><Input type="file" required accept=".geojson,.json,application/geo+json,application/json" onChange={(e) => setFile(e.target.files?.[0] ?? null)} /></Field>
      <Field label="Lapisan"><Select value={f.Layer} onChange={set('Layer')}><option value="ForestZone">Zon hutan / kawasan dilindungi</option><option value="ForestDistrict">Daerah hutan</option><option value="ForestCompartment">Kompartmen</option><option value="StateBoundary">Sempadan negeri</option></Select></Field>
      <Field label="Nama set data"><Input required value={f.Name} onChange={set('Name')} /></Field>
      <Field label="Penjaga data"><Input required value={f.Custodian} onChange={set('Custodian')} placeholder="cth. Jabatan Perhutanan Negeri Pahang" /></Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="URL sumber"><Input value={f.SourceUrl} onChange={set('SourceUrl')} /></Field>
        <Field label="Lesen / kebenaran"><Input value={f.License} onChange={set('License')} /></Field>
        <Field label="Versi"><Input value={f.Version} onChange={set('Version')} /></Field>
        <Field label="Tarikh berkuat kuasa"><Input type="date" value={f.EffectiveDate} onChange={set('EffectiveDate')} /></Field>
      </div>
      <label className="flex min-h-11 items-center gap-2 text-sm"><input type="checkbox" className="size-4 accent-forest" checked={f.IsAuthoritative === 'true'} onChange={(e) => setF({ ...f, IsAuthoritative: String(e.target.checked) })} /> Data rasmi dengan kebenaran bertulis penjaga data</label>
      {f.Layer === 'ForestZone' && <div className="grid grid-cols-2 gap-3">
        <Field label="Kategori tetap"><Select value={f.Category} onChange={set('Category')}>{Object.entries(categoryLabel).filter(([k]) => k !== 'Unclassified').map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="atau medan kategori" hint="Nilai mesti sepadan dengan kod kategori."><Input value={f.CategoryField} onChange={set('CategoryField')} /></Field>
        <Field label="Medan status sah"><Input value={f.LegalStatusField} onChange={set('LegalStatusField')} /></Field>
      </div>}
      <div className="grid grid-cols-2 gap-3">
        <Field label="Medan nama"><Input value={f.NameField} onChange={set('NameField')} /></Field>
        <Field label="Medan kod / rujukan"><Input value={f.CodeField} onChange={set('CodeField')} /></Field>
      </div>
      <Field label="Nota"><Textarea value={f.Notes} onChange={set('Notes')} /></Field>
      <ErrorBox error={error} />
      <Button type="submit" disabled={busy || !file}>{busy ? 'Mengimport…' : 'Import'}</Button>
    </form>
  )
}
