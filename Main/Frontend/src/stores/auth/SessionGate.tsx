import { Button } from '../../components/ui'

/** Held while a reload restores the session, so the sign-in page never appears and then disappears. */
export default function SessionGate({ unreachable, onRetry }: { unreachable: boolean; onRetry: () => void }) {
  return (
    <main className="session-gate">
      {unreachable ? (
        <div className="session-gate-body" role="alert">
          <h1>We could not reach the server</h1>
          <p>Check your connection and try again. You have not been signed out.</p>
          <Button variant="primary" onClick={onRetry}>Try again</Button>
        </div>
      ) : (
        <p className="session-gate-body session-gate-waiting" role="status">Restoring your session…</p>
      )}
    </main>
  )
}
