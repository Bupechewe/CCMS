import { Skeleton } from '../components/ui'
import { useState } from 'react'
import axios from 'axios'
import { ArrowRight } from 'lucide-react'
import { Link } from 'react-router'
import { publishWorkflow, type WorkflowDefinition, type WorkflowDraft } from '../api/workflows'
import { WorkflowDraftEditor } from '../components/WorkflowDraftEditor'
import { DashboardHeader, WorkspaceError, WorkspacePanel } from '../components/WorkspacePanels'
import { useWorkflows } from '../hooks/useWorkflows'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

function createDraft(workflow?: WorkflowDefinition): WorkflowDraft {
  return workflow ? {
    name: workflow.name,
    states: workflow.states.map((state) => ({
      key: String(state.id), name: state.name, lifecycleStage: state.lifecycleStage, isInitial: state.isInitial,
    })),
    transitions: workflow.transitions.map((edge) => ({ fromKey: String(edge.fromStateId), toKey: String(edge.toStateId) })),
  } : {
    name: '',
    states: [
      { key: 'received', name: 'Received', lifecycleStage: 'Active', isInitial: true },
      { key: 'resolved', name: 'Resolved', lifecycleStage: 'Resolved', isInitial: false },
    ],
    transitions: [{ fromKey: 'received', toKey: 'resolved' }],
  }
}

export default function WorkflowConfigurationPage() {
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id
  const query = useWorkflows(organizationId)
  const [editor, setEditor] = useState<{ expectedId: number | null; draft: WorkflowDraft }>()
  const [review, setReview] = useState<{ expectedId: number | null; draft?: WorkflowDraft }>()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string>()
  const [success, setSuccess] = useState<string>()
  const current = query.data?.find((workflow) => workflow.isCurrentIntake)
  const currentId = current?.id ?? null
  const earlier = query.data?.filter((workflow) => workflow.id !== currentId) ?? []
  const staleDraft = editor && editor.expectedId !== currentId

  function beginRevision() {
    setError(undefined)
    setSuccess(undefined)
    setEditor({ expectedId: currentId, draft: createDraft(current) })
  }

  async function confirmPublication() {
    if (!organizationId || !review || pending) return
    setPending(true)
    setError(undefined)
    setSuccess(undefined)
    try {
      const result = await publishWorkflow(organizationId, review.expectedId, review.draft)
      setSuccess(`${result.name} was published. New complaints will start in ${result.initialState}.`)
      setReview(undefined)
      setEditor(undefined)
      await query.refetch()
    } catch (caught) {
      if (axios.isAxiosError<{ message?: string }>(caught)) {
        if (caught.response?.status === 409) {
          setReview(undefined)
          await query.refetch()
        }
        setError(caught.response?.data?.message ?? 'Unable to publish the workflow. Try again.')
      } else {
        setError('Unable to publish the workflow. Try again.')
      }
    } finally {
      setPending(false)
    }
  }

  return (
    <div className="workspace">
      <DashboardHeader title="Workflow management" context={activeOrganization?.name}
        description="Choose where new complaints start and how they can move toward resolution.">
        <Link to="/settings/setup" className="workspace-primary">Back to organization setup<ArrowRight size={16} aria-hidden="true" /></Link>
      </DashboardHeader>
      {success && <p className="setup-success" role="status">{success}</p>}
      {error && <p className="workspace-error" role="alert">{error}</p>}
      {query.isError ? <WorkspaceError message="Unable to load workflows." onRetry={() => void query.refetch()} error={query.error} />
        : !query.data ? <Skeleton label="Loading workflows…" rows={4} /> : (
          <>
            <WorkspacePanel title="Current intake workflow">
              {current ? <WorkflowOverview workflow={current} /> : <p className="workspace-empty">Use the standard workflow or publish your own.</p>}
              {!editor && !review && <div className="flex flex-wrap gap-3">
                <button type="button" className="primary-button" disabled={pending} onClick={() => { setError(undefined); setReview({ expectedId: currentId }) }}>Use standard workflow</button>
                <button type="button" className="workspace-secondary" disabled={pending} onClick={beginRevision}>{current ? 'Create a revision' : 'Design a custom workflow'}</button>
              </div>}
            </WorkspacePanel>

            {editor && !review && <WorkspacePanel title="Draft revision">
              {staleDraft && <div className="workspace-error"><p>The active workflow changed. Review the current workflow before continuing with this draft.</p>
                <button type="button" className="workspace-secondary" onClick={() => setEditor({ ...editor, expectedId: currentId })}>Continue against current version</button></div>}
              <WorkflowDraftEditor draft={editor.draft} blocked={Boolean(staleDraft)}
                onChange={(draft) => setEditor({ ...editor, draft })}
                onCancel={() => { setEditor(undefined); setError(undefined) }}
                onReview={() => { setError(undefined); setReview(editor) }} />
            </WorkspacePanel>}

            {review && <WorkspacePanel title="Confirm publication">
              <p className="text-sm leading-6">New complaints will use {review.draft ? `“${review.draft.name}”` : 'the standard complaint workflow'}. Existing complaints will continue with the workflow they started in.</p>
              <p className="workspace-meta">{review.draft
                ? `Starting state: ${review.draft.states.find((state) => state.isInitial)?.name ?? 'Choose a starting state'} · ${review.draft.states.length} states · ${review.draft.transitions.length} transitions`
                : 'Submitted, In progress, Resolved, and Closed. Resolved and closed cases can reopen to In progress.'}</p>
              {review.draft && <ul className="workflow-edges" aria-label="Transitions to publish">
                {review.draft.transitions.map((edge, index) => <li key={index}>
                  {review.draft?.states.find((state) => state.key === edge.fromKey)?.name}<ArrowRight size={16} aria-hidden="true" />
                  {review.draft?.states.find((state) => state.key === edge.toKey)?.name}
                </li>)}
              </ul>}
              <div className="flex flex-wrap gap-3">
                <button type="button" className="primary-button" disabled={pending} onClick={() => void confirmPublication()}>{pending ? 'Publishing…' : 'Publish workflow'}</button>
                <button type="button" className="workspace-secondary" disabled={pending} onClick={() => { setReview(undefined); setError(undefined) }}>{editor ? 'Back to draft' : 'Cancel'}</button>
              </div>
            </WorkspacePanel>}

            {earlier.length > 0 && <WorkspacePanel title="Earlier workflow definitions">
              {earlier.map((workflow) => <details key={workflow.id} className="workflow-history">
                <summary>{workflow.name} <span className="workspace-meta">{workflow.isActive ? 'Available to existing cases' : 'Inactive'}</span></summary>
                <WorkflowOverview workflow={workflow} />
              </details>)}
            </WorkspacePanel>}
          </>
        )}
    </div>
  )
}

function WorkflowOverview({ workflow }: { workflow: WorkflowDefinition }) {
  return (
    <div className="setup-form setup-form-wide">
      <p className="text-base font-semibold">{workflow.name}</p>
      <ul className="workflow-states" aria-label="Workflow states">
        {workflow.states.map((state) => <li key={state.id}><strong>{state.name}</strong>
          <span className="workspace-meta">{state.lifecycleStage}{state.isInitial ? ' · Starts here' : ''}</span></li>)}
      </ul>
      <ul className="workflow-edges" aria-label="Allowed transitions">
        {workflow.transitions.map((edge) => <li key={edge.id}>{edge.fromState}<ArrowRight size={16} aria-hidden="true" />{edge.toState}</li>)}
      </ul>
    </div>
  )
}
