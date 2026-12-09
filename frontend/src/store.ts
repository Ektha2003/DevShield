import { create } from 'zustand'
type UiState = { workspaceId: string; collapsed: boolean; light: boolean; selectWorkspace: (id: string) => void; toggleSidebar: () => void; toggleTheme: () => void }
export const useUi = create<UiState>((set) => ({
  workspaceId: localStorage.getItem('devshield-workspace') ?? '',
  collapsed: localStorage.getItem('devshield-sidebar') === 'collapsed',
  light: localStorage.getItem('devshield-theme') === 'light',
  selectWorkspace: (workspaceId) => { localStorage.setItem('devshield-workspace', workspaceId); set({ workspaceId }) },
  toggleSidebar: () => set((state) => { const collapsed = !state.collapsed; localStorage.setItem('devshield-sidebar', collapsed ? 'collapsed' : 'open'); return { collapsed } }),
  toggleTheme: () => set((state) => { const light = !state.light; localStorage.setItem('devshield-theme', light ? 'light' : 'dark'); return { light } }),
}))
