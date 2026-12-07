import { apiClient } from './client'

export type LifecycleStage = 'Active' | 'Resolved' | 'Closed'

export interface WorkflowState {
  id: number
  name: string
  code: string
  isInitial: boolean
  isFinal: boolean
  lifecycleStage: LifecycleStage
  displayOrder: number
}

export interface WorkflowTransition {
  id: number
  name: string
  fromStateId: number
  fromState: string
  toStateId: number
  toState: string
}

export interface WorkflowDefinition {
  id: number
  name: string
  isActive: boolean
  isCurrentIntake: boolean
  createdAt: string
  states: WorkflowState[]
  transitions: WorkflowTransition[]
}

export interface WorkflowDraft {
  name: string
  states: Array<{ key: string; name: string; lifecycleStage: LifecycleStage; isInitial: boolean }>
  transitions: Array<{ fromKey: string; toKey: string }>
}

export async function getWorkflows(organizationId: number, signal?: AbortSignal): Promise<WorkflowDefinition[]> {
  const response = await apiClient.get<WorkflowDefinition[]>(
    `/organizations/${organizationId}/workflows`, { signal },
  )
  return response.data
}

export async function publishWorkflow(organizationId: number, expectedIntakeWorkflowId: number | null, draft?: WorkflowDraft) {
  const response = await apiClient.post<{ id: number; name: string; initialState: string }>(
    `/organizations/${organizationId}/workflows/publish`,
    { expectedIntakeWorkflowId, useStandard: draft === undefined, ...draft },
  )
  return response.data
}
