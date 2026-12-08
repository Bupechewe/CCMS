import { config } from 'zod'

// The content security policy forbids eval. Without this, zod probes for it and the browser reports a violation.
config({ jitless: true })
