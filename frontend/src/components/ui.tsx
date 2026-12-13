import { cva, type VariantProps } from 'class-variance-authority'
import type { ButtonHTMLAttributes, HTMLAttributes, InputHTMLAttributes } from 'react'
import { cn } from '../lib/utils'
import { toneClass } from '../lib/tone'
 
const buttonStyles = cva('inline-flex items-center justify-center gap-2 rounded-md text-sm font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo-400 disabled:pointer-events-none disabled:opacity-50', { variants: { variant: { default: 'bg-indigo-500 text-white hover:bg-indigo-400', secondary: 'bg-slate-800 text-slate-100 hover:bg-slate-700', outline: 'border border-slate-700 bg-transparent hover:bg-slate-800', ghost: 'hover:bg-slate-800', destructive: 'bg-red-600 text-white hover:bg-red-500' }, size: { default: 'h-9 px-4', sm: 'h-8 px-3 text-xs', icon: 'h-9 w-9' } }, defaultVariants: { variant: 'default', size: 'default' } })
type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & VariantProps<typeof buttonStyles>
export function Button({ className, variant, size, ...props }: ButtonProps) { return <button className={cn(buttonStyles({ variant, size }), className)} {...props}/> }
export function Card({ className, ...props }: HTMLAttributes<HTMLDivElement>) { return <section className={cn('rounded-lg border border-slate-800 bg-slate-900 p-5 text-slate-100', className)} {...props}/> }
export function Input({ className, ...props }: InputHTMLAttributes<HTMLInputElement>) { return <input className={cn('h-10 w-full rounded-md border border-slate-700 bg-slate-950 px-3 text-sm text-slate-100 placeholder:text-slate-500 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo-400', className)} {...props}/> }
type BadgeProps = HTMLAttributes<HTMLSpanElement> & { tone?: string | null }
export function Badge({ className, tone, children, ...props }: BadgeProps) {
  const label = typeof children === 'string' || typeof children === 'number' ? String(children) : 'neutral'
  return <span className={cn('badge', toneClass(tone ?? label), className)} {...props}>{children}</span>
}