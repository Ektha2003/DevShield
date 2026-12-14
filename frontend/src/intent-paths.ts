import { validGlob } from './intent-form-schema'

// Greedy wildcard matching with a single fallback per level avoids regex backtracking.
function matches<T>(pattern: T[], value: T[], star: T, equal: (a:T,b:T)=>boolean) {
  let p = 0, v = 0, fallback = -1, resume = 0
  while (v < value.length) {
    if (pattern[p] === star) { fallback = p++; resume = v }
    else if (p < pattern.length && equal(pattern[p], value[v])) { p++; v++ }
    else if (fallback >= 0) { p = fallback + 1; v = ++resume }
    else return false
  }
  while (pattern[p] === star) p++
  return p === pattern.length
}

export function globMatcher(pattern:string) {
  if (!validGlob(pattern)) return () => false
  if (!/[*?]/.test(pattern)) return (path:string) => path === pattern
  const parts = pattern.split('/')
  // The slash before a terminal ** is mandatory after a literal path segment.
  if (parts.at(-1)==='**' && parts.some(p=>p!=='**')) parts.splice(parts.length-1,0,'?*')
  return (path:string) => {
    return matches(parts,path.split('/'),'**',(a,b)=>a===b || (/[*?]/.test(a) &&
      matches(a.split(''),b.split(''),'*',(x,y)=> x==='?' || x===y)))
  }
}

export function toggle(values:string[], path:string) {
  return values.includes(path) ? values.filter(p=>p!==path) : [...values,path]
}
