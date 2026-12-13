import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, Navigate, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth'
import { Button, ErrorBox, Field, Input, useAction } from '../ui'

function Frame({ title, children }: { title: string; children: ReactNode }) {
  return (
    <main className="flex min-h-full items-start justify-center px-4 py-10 md:items-center">
      <div className="w-full max-w-md">
        <p className="text-lg font-semibold text-forest">ForestGuard</p>
        <p className="mb-6 text-sm text-ink-soft">Sistem permit dan pemantauan pembalakan negeri Pahang</p>
        <div className="rounded border border-line bg-panel p-6">
          <h1 className="mb-4 text-xl font-semibold">{title}</h1>
          {children}
        </div>
      </div>
    </main>
  )
}

export function LoginPage() {
  const { login, user } = useAuth()
  const nav = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const a = useAction()
  if (user) return <Navigate to="/" replace />
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if ((await a.run(() => login(email, password).then(() => true))) === true) nav('/')
  }
  return (
    <Frame title="Log masuk">
      <form onSubmit={submit} className="space-y-4">
        <Field label="E-mel"><Input type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
        <Field label="Kata laluan"><Input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
        <ErrorBox error={a.error} />
        <Button type="submit" disabled={a.busy} className="w-full">{a.busy ? 'Sedang log masuk…' : 'Log masuk'}</Button>
      </form>
      <p className="mt-5 border-t border-line pt-4 text-sm text-ink-soft">
        Syarikat pembalakan baharu? <Link to="/register" className="font-medium text-forest underline underline-offset-2 hover:no-underline">Daftar syarikat</Link>
      </p>
    </Frame>
  )
}

export function RegisterPage() {
  const { register, user } = useAuth()
  const nav = useNavigate()
  const a = useAction()
  const [f, setF] = useState({ fullName: '', email: '', phone: '', password: '', companyName: '', registrationNo: '', address: '', contactEmail: '', contactPhone: '' })
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value })
  if (user) return <Navigate to="/" replace />
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const ok = await a.run(() => register({
      email: f.email, password: f.password, fullName: f.fullName, phone: f.phone || null,
      company: { name: f.companyName, registrationNo: f.registrationNo, address: f.address, contactEmail: f.contactEmail || f.email, contactPhone: f.contactPhone || null },
    }).then(() => true))
    if (ok) nav('/applications')
  }
  return (
    <Frame title="Daftar syarikat">
      <form onSubmit={submit} className="space-y-4">
        <fieldset className="space-y-3">
          <legend className="mb-1 text-sm font-semibold">Wakil sah syarikat</legend>
          <Field label="Nama penuh"><Input required value={f.fullName} onChange={set('fullName')} /></Field>
          <Field label="E-mel"><Input type="email" autoComplete="email" required value={f.email} onChange={set('email')} /></Field>
          <Field label="No. telefon"><Input type="tel" value={f.phone} onChange={set('phone')} /></Field>
          <Field label="Kata laluan" hint="Sekurang-kurangnya 10 aksara, dengan huruf dan nombor."><Input type="password" autoComplete="new-password" required minLength={10} value={f.password} onChange={set('password')} /></Field>
        </fieldset>
        <fieldset className="space-y-3 border-t border-line pt-4">
          <legend className="mb-1 pt-4 text-sm font-semibold">Maklumat syarikat</legend>
          <Field label="Nama syarikat berdaftar"><Input required value={f.companyName} onChange={set('companyName')} /></Field>
          <Field label="No. pendaftaran SSM"><Input required value={f.registrationNo} onChange={set('registrationNo')} /></Field>
          <Field label="Alamat berdaftar"><Input required value={f.address} onChange={set('address')} /></Field>
          <Field label="E-mel rasmi syarikat" hint="Kosongkan untuk guna e-mel wakil."><Input type="email" value={f.contactEmail} onChange={set('contactEmail')} /></Field>
        </fieldset>
        <p className="text-xs text-ink-soft">Syarikat akan berstatus "menunggu pengesahan" sehingga disahkan oleh pegawai. Draf permohonan boleh disediakan sementara menunggu, tetapi permit hanya boleh diluluskan selepas pengesahan.</p>
        <ErrorBox error={a.error} />
        <Button type="submit" disabled={a.busy} className="w-full">{a.busy ? 'Sedang mendaftar…' : 'Daftar syarikat dan akaun'}</Button>
      </form>
      <p className="mt-5 border-t border-line pt-4 text-sm text-ink-soft">Sudah ada akaun? <Link to="/login" className="font-medium text-forest underline underline-offset-2 hover:no-underline">Log masuk</Link></p>
    </Frame>
  )
}
