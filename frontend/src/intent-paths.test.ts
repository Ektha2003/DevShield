import { expect, it } from 'vitest'
import { globMatcher, toggle } from './intent-paths'
import { validGlob } from './intent-form-schema'

it.each([
  ['src/**/*.cs','src/Service.cs',true],
  ['src/**/*.cs','src/x/y/Service.cs',true],
  ['src/*.cs','src/x/Service.cs',false],
  ['src/Service?.cs','src/Service1.cs',true],
  ['src/**','Src/Service.cs',false],
  ['**/*.cs','Service.cs',true],
  ['src/**','src',false],
  ['a/**/b/**','a/z/b',false],
  ['a/**/b/**','a/z/b/c',true],
  ['a/b[1].cs','a/b[1].cs',true],
])('previews %s against %s', (pattern,path,expected)=>{
  expect(globMatcher(pattern as string)(path as string)).toBe(expected)
})
it.each(['../src/**','/src/**','a//b','src/a**','C:\\key','a/./b','**/..'])('rejects %s',pattern=>{
  expect(validGlob(pattern)).toBe(false)
})
it('removes only the toggled path',()=>{
  expect(toggle(['a/**','b.cs'],'a/**')).toEqual(['b.cs'])
})
