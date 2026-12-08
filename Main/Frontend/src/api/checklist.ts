import { apiClient } from './client'

export interface ChecklistStep {
  key: string
  title: string
  help: string
  done: boolean
  manual: boolean
}

export interface Checklist {
  role: string
  title: string
  dismissed: boolean
  steps: ChecklistStep[]
}

export async function getChecklists(): Promise<Checklist[]> {
  return (await apiClient.get<Checklist[]>('/me/checklist')).data
}

export async function setChecklistStep(role: string, step: string, done: boolean): Promise<void> {
  await apiClient.put(`/me/checklist/${role}/steps/${step}`, { done })
}

export async function dismissChecklist(role: string): Promise<void> {
  await apiClient.post(`/me/checklist/${role}/dismiss`)
}

export async function replayChecklist(role: string): Promise<void> {
  await apiClient.post(`/me/checklist/${role}/replay`)
}
