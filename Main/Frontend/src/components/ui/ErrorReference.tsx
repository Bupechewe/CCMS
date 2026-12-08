import { errorReference } from './errors'

/** The small line a person can quote so the failure can be found in the server's log. */
export function ErrorReference({ error, value = errorReference(error) }: { error?: unknown; value?: string }) {
  return value ? <small className="ui-reference">Reference: {value}</small> : null
}
