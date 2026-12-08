import { Link } from 'react-router'

/** Privacy and terms, for the foot of a page. With a slug they show that organization's wording. */
export function LegalLinks({ slug, className = '' }: { slug?: string; className?: string }) {
  const base = slug ? `/public/organizations/${encodeURIComponent(slug)}` : '/legal'
  return (
    <nav aria-label="Legal" className={`legal-links ${className}`.trim()}>
      <Link to={`${base}/privacy`}>Privacy</Link>
      <Link to={`${base}/terms`}>Terms</Link>
    </nav>
  )
}
