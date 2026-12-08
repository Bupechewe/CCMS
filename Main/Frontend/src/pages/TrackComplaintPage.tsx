import { useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { Link, useNavigate } from 'react-router'
import { PublicHomeLink } from './PublicEntryPages'
import { LegalLinks } from '../components/LegalLinks'

export default function TrackComplaintPage() {
  usePageTitle('Track a complaint')
  const [reference, setReference] = useState('')
  const navigate = useNavigate()

  return <main className="mx-auto max-w-lg px-4 py-10">
    <PublicHomeLink />
    <h1 className="mt-8 text-2xl font-bold">Track a complaint</h1>
    <p className="my-3 text-sm">Enter the reference from your submission receipt. Have your tracking credential ready.</p>
    <form className="setup-form" onSubmit={(event) => {
      event.preventDefault()
      void navigate(`/public/complaints/${encodeURIComponent(reference.trim().toUpperCase())}/track`)
    }}>
      <label htmlFor="tracking-reference">Complaint reference</label>
      <input id="tracking-reference" className="form-input" required maxLength={40} autoComplete="off"
        value={reference} onChange={(event) => setReference(event.target.value)} />
      <button className="primary-button" disabled={!reference.trim()}>Continue</button>
    </form>
    <p className="mt-5 text-sm">Submitted with an account? <Link className="workspace-link" to="/my-complaints">View my complaints</Link></p>
    <LegalLinks className="mt-8" />
  </main>
}
