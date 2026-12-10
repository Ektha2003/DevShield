import { useState } from 'react'

type Order = { id: number; code: string; total: number }

export function Checkout() {
  const [order, setOrder] = useState<Order | null>(null)
  async function load() {
    const response = await fetch('/api/orders/1')
    if (response.ok) setOrder(await response.json() as Order)
  }
  return <main><button onClick={load}>Load order</button>{order && <output>{order.code}: {order.total}</output>}</main>
}
