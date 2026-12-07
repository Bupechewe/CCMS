import { Check, Copy } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { shortReference } from './reference'

export function ReferenceCode({ reference, className = '', full = false }: { reference: string; className?: string; full?: boolean }) {
  const [copied, setCopied] = useState(false)
  const timer = useRef<number>(undefined)
  useEffect(() => () => window.clearTimeout(timer.current), [])

  async function copy() {
    try {
      await navigator.clipboard.writeText(reference)
      setCopied(true)
      window.clearTimeout(timer.current)
      timer.current = window.setTimeout(() => setCopied(false), 2000)
    } catch {
      setCopied(false)
    }
  }

  return (
    <span className={`ui-reference ${className}`.trim()}>
      <code title={reference} aria-label={`Reference ${reference}`}>{full ? reference : shortReference(reference)}</code>
      <button type="button" className="ui-reference-copy" onClick={() => void copy()} aria-label={`Copy reference ${reference}`}>
        {copied ? <Check size={14} aria-hidden="true" /> : <Copy size={14} aria-hidden="true" />}
        <span aria-live="polite">{copied ? 'Copied' : 'Copy'}</span>
      </button>
    </span>
  )
}
