import type { PublicSubmissionResult, SubmissionMode } from './public-complaints'

let receipt: { result: PublicSubmissionResult; mode: SubmissionMode } | undefined

// Keep the one-time credential in memory so router history and URLs never persist it.
export function rememberSubmission(result: PublicSubmissionResult, mode: SubmissionMode) {
  receipt = { result, mode }
}

export function readSubmission(reference?: string) {
  return receipt?.result.reference === reference ? receipt : undefined
}

export function clearSubmission(reference: string) {
  if (readSubmission(reference)) receipt = undefined
}
