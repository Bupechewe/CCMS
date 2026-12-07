import type { LifecycleStage, WorkflowDraft } from '../api/workflows'

const stages: LifecycleStage[] = ['Active', 'Resolved', 'Closed']

export function WorkflowDraftEditor({ draft, onChange, onReview, onCancel, blocked }: {
  draft: WorkflowDraft
  onChange: (draft: WorkflowDraft) => void
  onReview: () => void
  onCancel: () => void
  blocked: boolean
}) {
  function updateState(key: string, values: Partial<WorkflowDraft['states'][number]>) {
    onChange({ ...draft, states: draft.states.map((state) => state.key === key ? { ...state, ...values } : state) })
  }

  function removeState(key: string) {
    onChange({
      ...draft,
      states: draft.states.filter((state) => state.key !== key),
      transitions: draft.transitions.filter((edge) => edge.fromKey !== key && edge.toKey !== key),
    })
  }

  function updateEdge(index: number, change: Partial<WorkflowDraft['transitions'][number]>) {
    onChange({
      ...draft,
      transitions: draft.transitions.map((edge, position) => position === index ? { ...edge, ...change } : edge),
    })
  }

  return (
    <form className="setup-form setup-form-wide" onSubmit={(event) => { event.preventDefault(); onReview() }}>
      <div className="workspace-field">
        <label htmlFor="workflow-name">Workflow name</label>
        <input id="workflow-name" className="form-input" required minLength={2} maxLength={160} value={draft.name}
          onChange={(event) => onChange({ ...draft, name: event.target.value })} />
      </div>
      <fieldset className="setup-form setup-form-wide">
        <legend>States</legend>
        <p className="workspace-meta">Choose one Active starting state and give every Active state a path to resolution.</p>
        {draft.states.map((state, index) => (
          <div className="workspace-filters workflow-editor-row" key={state.key}>
            <div className="workspace-field grow">
              <label htmlFor={`state-name-${state.key}`}>State {index + 1} name</label>
              <input id={`state-name-${state.key}`} className="form-input" required maxLength={50} value={state.name}
                onChange={(event) => updateState(state.key, { name: event.target.value })} />
            </div>
            <div className="workspace-field">
              <label htmlFor={`state-stage-${state.key}`}>Lifecycle stage</label>
              <select id={`state-stage-${state.key}`} className="form-input" value={state.lifecycleStage}
                onChange={(event) => {
                  const lifecycleStage = event.target.value as LifecycleStage
                  updateState(state.key, { lifecycleStage, isInitial: lifecycleStage === 'Active' && state.isInitial })
                }}>
                {stages.map((stage) => <option key={stage}>{stage}</option>)}
              </select>
            </div>
            <label className="workflow-start-control">
              <input type="radio" name="initial-state" required disabled={state.lifecycleStage !== 'Active'}
                aria-label={`Use ${state.name || 'state ' + (index + 1)} as the starting state`}
                checked={state.isInitial} onChange={() => onChange({
                  ...draft, states: draft.states.map((item) => ({ ...item, isInitial: item.key === state.key })),
                })} /> Starting state
            </label>
            <button type="button" className="workspace-secondary" disabled={draft.states.length <= 2}
              onClick={() => removeState(state.key)} aria-label={`Remove state ${index + 1}`}>Remove</button>
          </div>
        ))}
        <button type="button" className="workspace-secondary" disabled={draft.states.length >= 30}
          onClick={() => onChange({ ...draft, states: [...draft.states, { key: crypto.randomUUID(), name: '', lifecycleStage: 'Active', isInitial: false }] })}>Add state</button>
      </fieldset>
      <fieldset className="setup-form setup-form-wide">
        <legend>Allowed transitions</legend>
        <p className="workspace-meta">Resolving requires a summary. Closing requires a recorded resolution. Reopening requires a reason.</p>
        {draft.transitions.map((edge, index) => (
          <div className="workspace-filters workflow-editor-row" key={index}>
            {(['fromKey', 'toKey'] as const).map((key) => (
              <div key={key} className="workspace-field grow">
                <label htmlFor={`edge-${index}-${key}`}>Transition {index + 1} {key === 'fromKey' ? 'from' : 'to'}</label>
                <select id={`edge-${index}-${key}`} className="form-input" required value={edge[key]}
                  onChange={(event) => updateEdge(index, { [key]: event.target.value })}>
                  <option value="">Select a state</option>
                  {draft.states.map((state, position) => <option key={state.key} value={state.key}>{state.name || `State ${position + 1}`}</option>)}
                </select>
              </div>
            ))}
            <button type="button" className="workspace-secondary" disabled={draft.transitions.length <= 1}
              onClick={() => onChange({ ...draft, transitions: draft.transitions.filter((_, position) => position !== index) })}
              aria-label={`Remove transition ${index + 1}`}>Remove</button>
          </div>
        ))}
        <button type="button" className="workspace-secondary" disabled={draft.transitions.length >= 200}
          onClick={() => onChange({ ...draft, transitions: [...draft.transitions, { fromKey: '', toKey: '' }] })}>Add transition</button>
      </fieldset>
      <div className="flex flex-wrap gap-3">
        <button type="submit" className="primary-button" disabled={blocked}>Review publication</button>
        <button type="button" className="workspace-secondary" onClick={onCancel}>Discard draft</button>
      </div>
    </form>
  )
}
