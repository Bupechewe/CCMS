import { Skeleton } from './ui'
import { useState } from 'react'
import axios from 'axios'
import { Save } from 'lucide-react'
import type { ConfigurationItem, ItemRequest } from '../api/organization-configuration'

interface Props {
  title: string
  items: ConfigurationItem[]
  loading: boolean
  onCreate: (request: ItemRequest) => Promise<void>
  onUpdate: (id: number, request: ItemRequest) => Promise<void>
}

export default function ConfigurationTable({
  title,
  items,
  loading,
  onCreate,
  onUpdate,
}: Props) {
  const [editingId, setEditingId] = useState<number | null>(null)
  const [name, setName] = useState('')
  const [code, setCode] = useState('')
  const [description, setDescription] = useState('')
  const [isActive, setIsActive] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  function reset() {
    setEditingId(null)
    setName('')
    setCode('')
    setDescription('')
    setIsActive(true)
  }

  function edit(item: ConfigurationItem) {
    setEditingId(item.id)
    setName(item.name)
    setCode(item.code)
    setDescription(item.description ?? '')
    setIsActive(item.isActive)
  }

  async function save() {
    if (!name.trim() || !code.trim()) {
      setError('Name and code are required.')
      return
    }

    setBusy(true)
    setError(null)
    try {
      const request: ItemRequest = {
        name: name.trim(),
        code: code.trim().toUpperCase(),
        description: description.trim() || null,
        isActive,
      }
      if (editingId == null) await onCreate(request)
      else await onUpdate(editingId, request)
      reset()
    } catch (caught) {
      if (axios.isAxiosError(caught) && caught.response?.data) {
        const data = caught.response.data as { message?: string }
        setError(data.message ?? 'Unable to save configuration.')
      } else {
        setError('Unable to save configuration.')
      }
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="rounded-2xl border border-slate-200 bg-white shadow-sm">
      <div className="border-b border-slate-100 px-6 py-5">
        <h2 className="font-semibold text-slate-900">{title}</h2>
      </div>
      <div className="px-6 py-5">
        <div className="grid gap-3 sm:grid-cols-2">
          <div>
            <label htmlFor={`${title}-name`} className="mb-2 block text-sm font-medium text-slate-700">Name</label>
            <input id={`${title}-name`} value={name} onChange={(event) => setName(event.target.value)} maxLength={150} className="form-input" />
          </div>
          <div>
            <label htmlFor={`${title}-code`} className="mb-2 block text-sm font-medium text-slate-700">Code</label>
            <input id={`${title}-code`} value={code} onChange={(event) => setCode(event.target.value.toUpperCase())} maxLength={50} className="form-input" />
          </div>
          <div className="sm:col-span-2">
            <label htmlFor={`${title}-description`} className="mb-2 block text-sm font-medium text-slate-700">Description</label>
            <textarea id={`${title}-description`} value={description} onChange={(event) => setDescription(event.target.value)} maxLength={1000} className="form-input min-h-20" />
          </div>
          <label className="flex items-center gap-2 text-sm text-slate-700"><input type="checkbox" checked={isActive} onChange={(event) => setIsActive(event.target.checked)} />Active</label>
        </div>

        {error && <div role="alert" className="mt-4 rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700">{error}</div>}

        <div className="mt-4 flex gap-2">
          <button type="button" disabled={busy} onClick={() => void save()} className="primary-button"><Save size={16} aria-hidden="true" />{editingId == null ? 'Create' : 'Save changes'}</button>
          {editingId != null && <button type="button" disabled={busy} onClick={reset} className="rounded-xl border border-slate-200 px-4 py-2 text-sm font-semibold text-slate-700">Cancel</button>}
        </div>

        {loading ? (
          <Skeleton label={`Loading ${title.toLowerCase()}...`} variant="table" rows={4} />
        ) : items.length === 0 ? (
          <p className="mt-5 text-sm text-slate-500">No {title.toLowerCase()} configured.</p>
        ) : (
          <div className="mt-5 overflow-x-auto">
            <table className="stack-table w-full text-left text-sm">
              <thead className="text-xs uppercase text-slate-500"><tr><th className="py-3">Name</th><th className="py-3">Code</th><th className="py-3">Status</th><th className="py-3"><span className="sr-only">Actions</span></th></tr></thead>
              <tbody className="divide-y divide-slate-100">{items.map((item) => <tr key={item.id}><td data-label="Name" className="py-3 font-medium text-slate-800">{item.name}</td><td data-label="Code" className="py-3 text-slate-600">{item.code}</td><td data-label="Status" className="py-3"><span className={`rounded-full px-2 py-1 text-xs font-semibold ${item.isActive ? 'bg-emerald-50 text-emerald-700' : 'bg-slate-100 text-slate-600'}`}>{item.isActive ? 'Active' : 'Inactive'}</span></td><td data-label="Actions" className="py-3 text-right"><button type="button" onClick={() => edit(item)} className="rounded-lg border border-slate-200 px-3 py-2 text-xs font-semibold text-slate-700">Edit</button></td></tr>)}</tbody>
            </table>
          </div>
        )}
      </div>
    </section>
  )
}
