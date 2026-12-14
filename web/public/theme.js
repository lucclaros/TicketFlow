// Applies the saved theme before the first paint. "system" leaves the attribute unset.
try {
  const theme = localStorage.getItem('ticketflow-theme')
  if (theme === 'light' || theme === 'dark') document.documentElement.dataset.theme = theme
} catch {
  // Storage can be blocked; the system theme applies.
}
