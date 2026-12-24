export type Look = 'auto' | 'light' | 'dark'

/** Light, dark or as the device is set. Each device keeps its own choice; theme.js applies it when a page opens. */
export const currentLook = (): Look => (document.documentElement.dataset.look as Look | undefined) ?? 'auto'

export function setLook(look: Look) {
  if (look === 'auto') delete document.documentElement.dataset.look
  else document.documentElement.dataset.look = look
  try {
    if (look === 'auto') localStorage.removeItem('look')
    else localStorage.setItem('look', look)
  } catch {
    // Storage is blocked, so the choice lasts until the page closes.
  }
}
