import assert from 'node:assert/strict'
import test from 'node:test'
import { formatCurrency, formatNumber, formatDate, formatDateTime } from '../src/utils/formatters.js'

test('missing and nonnumeric amounts have a stable display', () => {
  for (const value of [undefined, null, Number.NaN]) {
    assert.equal(formatCurrency(value), '₹0.00')
    assert.equal(formatNumber(value), '0')
  }
})

test('quantity grouping and fractional units use Indian notation', () => {
  assert.equal(formatNumber(1234567.5), '12,34,567.5')
})

test('date columns distinguish absent from invalid input', () => {
  for (const render of [formatDate, formatDateTime]) {
    assert.equal(render(''), '-')
    assert.equal(render(null), '-')
    assert.equal(render('invalid-date'), 'invalid-date')
  }
})
