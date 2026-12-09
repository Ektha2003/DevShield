import assert from 'node:assert/strict'
import { test } from 'node:test'
import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { Checkout, getCheckoutTotal } from './Checkout.js'

test('posts the discount and renders the returned total', async (context) => {
  const fetch = context.mock.method(globalThis, 'fetch', async () => new Response('{"total":75}'))
  const total = await getCheckoutTotal(100, 25)
  const [path, request] = fetch.mock.calls[0].arguments
  assert.equal(path, '/api/orders/checkout')
  assert.equal(request.method, 'POST')
  assert.deepEqual(JSON.parse(request.body), { subtotal: 100, discount: 25 })
  assert.match(renderToStaticMarkup(createElement(Checkout, { total })), /aria-label="Checkout total">75\.00</)
})
