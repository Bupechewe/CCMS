/** Long references such as CMP-3F9A… are shown as CMP-3F9A…C21D with a Copy button for the full value. */
export function shortReference(reference: string): string {
  return reference.length > 14 ? `${reference.slice(0, 8)}…${reference.slice(-4)}` : reference
}
