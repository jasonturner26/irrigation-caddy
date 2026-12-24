// Runs before the page is drawn, so that a chosen look doesn't flash the other one first.
try {
  const look = localStorage.getItem('look')
  if (look === 'light' || look === 'dark') document.documentElement.dataset.look = look
} catch {
  // Storage is blocked. The app then follows the device.
}
