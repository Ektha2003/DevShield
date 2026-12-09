import { createElement } from 'react'

export async function getCheckoutTotal(subtotal, discount) {
  const response = await fetch('/api/orders/checkout', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ subtotal, discount }),
  })

  if (!response.ok) throw new Error('Checkout failed')
  const { total } = await response.json()
  return total
}

export function Checkout({ total }) {
  return createElement('output', { 'aria-label': 'Checkout total' }, total.toFixed(2))
}
