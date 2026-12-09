import type { Order } from './types'

export function Orders(): JSX.Element {
  const order: Order = { name: 'Test' }
  fetch('/api/Orders/list')
  fetch('/api/' + order.name)
  fetch('https://example.com/account?fixture=omit')
  return <div>{order.name}</div>
}
