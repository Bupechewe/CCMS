import { startStack } from './stack.mjs'

export default async function globalSetup() {
  const { stop, ...state } = await startStack()
  // Test processes are started after this, so they receive it.
  process.env.CCMS_STACK = JSON.stringify(state)
  return stop
}
