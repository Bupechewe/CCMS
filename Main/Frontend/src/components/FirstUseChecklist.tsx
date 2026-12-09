import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { CheckCircle2, Circle } from 'lucide-react'
import { Link } from 'react-router'
import { dismissChecklist, getChecklists, replayChecklist, setChecklistStep, type Checklist } from '../api/checklist'
import { refusalMessage } from '../api/api-error'
import { useAuth } from '../stores/auth/useAuth'
import { Button, ErrorReference, Message, Skeleton, useToast } from './ui'
import { WorkspacePanel } from './WorkspacePanels'

const queryKey = ['checklist']

function destination(step: string, platformAdmin: boolean): string {
  const routes: Record<string, string> = {
    'backup-codes': platformAdmin ? '/admin/account' : '/account',
    'submit-complaint': '/submit-complaint',
    'follow-progress': '/my-complaints',
    'open-queue': '/complaints',
    'reply': '/complaints',
    'update-status': '/complaints',
    'browse-queue': '/complaints',
    'open-complaint': '/complaints',
    'notification-settings': '/notifications',
    'complete-setup': '/settings/setup',
    'invite-colleague': '/settings',
    'confirm-legal-text': '/settings/legal',
    'submission-settings': '/settings',
    'second-admin': '/admin/admins',
    'check-health': '/admin/health',
  }
  return routes[step] ?? '/dashboard'
}

function useChecklistChange() {
  const queryClient = useQueryClient()
  const toast = useToast()
  const [busy, setBusy] = useState(false)

  async function change(action: () => Promise<void>) {
    setBusy(true)
    try {
      await action()
      await queryClient.invalidateQueries({ queryKey })
    } catch (error) {
      toast.error(refusalMessage(error, 'Unable to update the checklist.'))
    } finally {
      setBusy(false)
    }
  }

  return { busy, change }
}

const doneCount = (list: Checklist) => list.steps.filter((step) => step.done).length

/** First-use guidance on the home page. It never blocks anything and stays hidden once dismissed. */
export function FirstUseChecklist() {
  const { user } = useAuth()
  // Optional guidance: if it cannot be loaded the page simply does without it.
  const lists = useQuery({ queryKey, queryFn: getChecklists, staleTime: 0, retry: false })
  const { busy, change } = useChecklistChange()
  const platformAdmin = Boolean(user?.isPlatformAdmin)
  const visible = Array.isArray(lists.data) ? lists.data.filter((list) => !list.dismissed) : []
  if (visible.length === 0) return null

  return (
    <div className="workspace mb-5">
      {visible.map((list) => (
        <section key={list.role} className="ui-card page-enter checklist" aria-labelledby={`checklist-${list.role}`}>
          <div className="checklist-head">
            <div>
              <h2 id={`checklist-${list.role}`}>{list.title}</h2>
              <p className="workspace-meta">{doneCount(list)} of {list.steps.length} done</p>
            </div>
            <Button variant="secondary" disabled={busy} onClick={() => void change(() => dismissChecklist(list.role))}
              aria-label={`Hide ${list.title}`}>Hide</Button>
          </div>
          <progress className="checklist-progress" max={list.steps.length} value={doneCount(list)}
            aria-label={`${list.title} progress`} />
          <ul>
            {list.steps.map((step) => (
              <li key={step.key} className={step.done ? 'is-done' : undefined}>
                {step.manual ? (
                  <input type="checkbox" checked={step.done} disabled={busy} aria-label={`Mark "${step.title}" as done`}
                    onChange={(event) => {
                      const done = event.target.checked
                      void change(() => setChecklistStep(list.role, step.key, done))
                    }} />
                ) : (
                  <span className="checklist-mark" role="img" aria-label={step.done ? 'Done' : 'Not done yet'}>
                    {step.done ? <CheckCircle2 size={20} aria-hidden="true" /> : <Circle size={20} aria-hidden="true" />}
                  </span>
                )}
                <div>
                  <Link to={destination(step.key, platformAdmin)}>{step.title}</Link>
                  <p>{step.help}</p>
                </div>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  )
}

/** In account settings: bring a checklist back from the start. */
export function ChecklistSettingsPanel() {
  const lists = useQuery({ queryKey, queryFn: getChecklists, staleTime: 0 })
  const { busy, change } = useChecklistChange()
  const toast = useToast()

  return (
    <WorkspacePanel title="Getting started checklist">
      {lists.isPending && <Skeleton label="Loading your checklist…" rows={2} />}
      {lists.isError && <>
        <Message tone="error">Unable to load your checklist.<ErrorReference error={lists.error} /></Message>
        <Button variant="secondary" onClick={() => void lists.refetch()}>Try again</Button>
      </>}
      {Array.isArray(lists.data) && lists.data.length === 0 &&
        <p className="workspace-meta">There is no checklist for your account at the moment.</p>}
      {Array.isArray(lists.data) && lists.data.length > 0 && (
        <ul className="blocker-list">
          {lists.data.map((list) => (
            <li key={list.role} className="checklist-head">
              <p>
                {list.title}
                <span className="workspace-meta block">
                  {doneCount(list)} of {list.steps.length} done{list.dismissed ? ', hidden' : ', shown on your home page'}
                </span>
              </p>
              <Button variant="secondary" disabled={busy} aria-label={`Show again: ${list.title}, from the start`}
                onClick={() => void change(async () => {
                  await replayChecklist(list.role)
                  toast.success('The checklist is back on your home page.')
                })}>Show again</Button>
            </li>
          ))}
        </ul>
      )}
    </WorkspacePanel>
  )
}
