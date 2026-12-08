import { useState } from 'react'
import axios from 'axios'
import { useNavigate } from 'react-router'
import { revokeSessions } from '../../api/auth'
import { useConfirm } from '../../components/ui'
import { useAuth } from '../../stores/auth/useAuth'

/** Asks first, ends the sessions on the server, and only then forgets the session here. */
export function useConfirmedSignOut() {
  const [state, setState] = useState<'idle' | 'pending' | 'failed'>('idle')
  const { signOut } = useAuth()
  const confirm = useConfirm()
  const navigate = useNavigate()

  async function signOutEverywhere() {
    const confirmed = await confirm({
      title: 'Sign out?',
      message: 'Signing out ends your session on all of your devices, not only this one.',
      confirmLabel: 'Sign out',
    })
    if (!confirmed) return
    setState('pending')
    try {
      await revokeSessions()
    } catch (error) {
      if (!axios.isAxiosError(error) || error.response?.status !== 401) {
        setState('failed')
        return
      }
    }
    signOut()
    void navigate('/login', { replace: true })
  }

  return { state, signOutEverywhere }
}
