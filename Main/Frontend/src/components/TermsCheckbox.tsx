import type { InputHTMLAttributes, Ref } from 'react'

type Props = Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'id'> & {
  id: string
  slug?: string
  error?: string
  ref?: Ref<HTMLInputElement>
}

/** Agreement to the terms. The links open in a new tab so that nothing already typed is lost. */
export function TermsCheckbox({ id, slug, error, ref, ...input }: Props) {
  const base = slug ? `/public/organizations/${encodeURIComponent(slug)}` : '/legal'
  return (
    <div>
      <label htmlFor={id} className="terms-check">
        <input ref={ref} id={id} type="checkbox" aria-invalid={error ? true : undefined}
          aria-describedby={`${id}-links${error ? ` ${id}-error` : ''}`} {...input} />
        <span>I agree to the terms of use and have read the privacy notice.</span>
      </label>
      <p id={`${id}-links`} className="terms-check-links">
        Read the <a href={`${base}/terms`} target="_blank" rel="noopener noreferrer">terms of use</a> and the{' '}
        <a href={`${base}/privacy`} target="_blank" rel="noopener noreferrer">privacy notice</a> (opens in a new tab).
      </p>
      {error && <p id={`${id}-error`} role="alert" className="field-error">{error}</p>}
    </div>
  )
}
