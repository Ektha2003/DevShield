import path from 'node:path'
import ts from 'typescript'

const inputLimit = 128 * 1024 * 1024
const chunks = []
let bytes = 0
for await (const chunk of process.stdin) {
  bytes += chunk.length
  if (bytes > inputLimit) process.exit(2)
  chunks.push(chunk)
}
const { files, maxNodes, maxEdges } = JSON.parse(Buffer.concat(chunks).toString('utf8'))
const sources = new Map(files.map(file => ['/' + file.path, file.text]))
const options = { allowJs: true, noLib: true, noEmit: true, types: [], jsx: ts.JsxEmit.Preserve,
  target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.ESNext }

function resolve(from, specifier) {
  if (!specifier.startsWith('.')) return undefined
  const base = path.posix.normalize(path.posix.join(path.posix.dirname(from), specifier))
  return [base, ...['.ts', '.tsx', '.js', '.jsx'].map(ext => base + ext),
    ...['.ts', '.tsx', '.js', '.jsx'].map(ext => base + '/index' + ext)].find(item => sources.has(item))
}

const host = {
  getSourceFile: (name, target) => sources.has(name) ? ts.createSourceFile(name, sources.get(name), target, true) : undefined,
  getDefaultLibFileName: () => '/lib.d.ts',
  writeFile: () => { throw new Error('emit disabled') },
  getCurrentDirectory: () => '/',
  getCanonicalFileName: name => name,
  useCaseSensitiveFileNames: () => true,
  getNewLine: () => '\n',
  fileExists: name => sources.has(name),
  readFile: name => sources.get(name),
  resolveModuleNames: (names, from) => names.map(name => {
    const target = resolve(from, name)
    return target ? { resolvedFileName: target } : undefined
  })
}
const program = ts.createProgram([...sources.keys()], options, host)
const checker = program.getTypeChecker()
const nodes = []
const edges = []
const calls = []
const limitations = new Set()
const syntaxErrors = new Set()
const declarations = new Map()

function identity(node) {
  const source = node.getSourceFile()
  return 'ts:' + source.fileName.slice(1) + ':' + node.getStart(source)
}

function fileKey(source) { return 'file:' + source.fileName.slice(1) }

function owner(node, source) {
  for (let current = node; current; current = current.parent) {
    if (declarations.has(current)) return declarations.get(current)
  }
  return fileKey(source)
}

function walk(root, visit) {
  const pending = [root]
  while (pending.length) {
    const current = pending.pop()
    visit(current)
    const children = []
    ts.forEachChild(current, child => { children.push(child) })
    for (let index = children.length - 1; index >= 0; index--) pending.push(children[index])
  }
}

function edge(source, target, kind, evidence) {
  if (edges.length >= maxEdges) {
    limitations.add('typescript-edge-limit')
    return
  }
  edges.push({ source, target, kind, evidence })
}

function declare(node, kind, label, source) {
  if (nodes.length >= maxNodes) {
    limitations.add('typescript-node-limit')
    return
  }
  const key = identity(node)
  declarations.set(node, key)
  nodes.push({ key, kind, label: label.slice(0, 400), path: source.fileName.slice(1),
    line: source.getLineAndCharacterOfPosition(node.getStart(source)).line + 1, evidence: 'Syntax' })
  edge(owner(node.parent, source), key, 'Contains', 'Syntax')
}

function functionKind(name, body) {
  if (!body || !/^[A-Z]/.test(name)) return 'Function'
  let jsx = false
  walk(body, child => {
    if (ts.isJsxElement(child) || ts.isJsxSelfClosingElement(child) || ts.isJsxFragment(child)) jsx = true
  })
  return jsx ? 'ReactComponent' : 'Function'
}

for (const source of program.getSourceFiles()) {
  if (source.parseDiagnostics.length) {
    limitations.add('typescript-syntax-errors')
    syntaxErrors.add(source.fileName.slice(1))
  }
  walk(source, node => {
    if (ts.isFunctionDeclaration(node) && node.name) {
      declare(node, functionKind(node.name.text, node.body), node.name.text, source)
    } else if (ts.isVariableDeclaration(node) && ts.isIdentifier(node.name) && node.initializer &&
      (ts.isArrowFunction(node.initializer) || ts.isFunctionExpression(node.initializer))) {
      declare(node, functionKind(node.name.text, node.initializer.body), node.name.text, source)
    } else if ((ts.isClassDeclaration(node) || ts.isInterfaceDeclaration(node) || ts.isTypeAliasDeclaration(node)) && node.name) {
      declare(node, ts.isClassDeclaration(node) ? 'Class' : 'Dto', node.name.text, source)
    }
  })
}

function extractCall(node, source) {
  const expression = node.expression
  let method
  if (ts.isIdentifier(expression) && expression.text === 'fetch') {
    method = 'GET'
    if (node.arguments.length > 1) {
      const config = node.arguments[1]
      const property = ts.isObjectLiteralExpression(config) && config.properties.find(item =>
        ts.isPropertyAssignment(item) && item.name.getText(source).replace(/['"]/g, '') === 'method')
      method = property && ts.isStringLiteral(property.initializer) ? property.initializer.text.toUpperCase() : undefined
    }
  } else if (ts.isPropertyAccessExpression(expression) && ts.isIdentifier(expression.expression) &&
    expression.expression.text === 'axios' && ['get', 'post', 'put', 'patch', 'delete', 'head', 'options'].includes(expression.name.text)) {
    method = expression.name.text.toUpperCase()
  } else {
    if (expression.kind === ts.SyntaxKind.ImportKeyword) limitations.add('typescript-dynamic-import')
    return
  }
  const target = node.arguments[0]
  if (!target || !method || !['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS'].includes(method) ||
    (!ts.isStringLiteral(target) && !ts.isNoSubstitutionTemplateLiteral(target))) {
    limitations.add('typescript-dynamic-api-call')
    return
  }
  if (calls.length < maxNodes) {
    calls.push({ source: owner(node, source), path: source.fileName.slice(1), method, target: target.text.slice(0, 500) })
  } else {
    limitations.add('typescript-api-call-limit')
  }
}

for (const source of program.getSourceFiles()) {
  walk(source, node => {
    if ((ts.isImportDeclaration(node) || ts.isExportDeclaration(node)) && node.moduleSpecifier &&
      ts.isStringLiteral(node.moduleSpecifier)) {
      const target = resolve(source.fileName, node.moduleSpecifier.text)
      if (target) edge(fileKey(source), 'file:' + target.slice(1), ts.isImportDeclaration(node) ? 'Imports' : 'Exports', 'Static')
      else if (node.moduleSpecifier.text.startsWith('.')) limitations.add('typescript-unresolved-relative-module')
    } else if (ts.isExportAssignment(node) && ts.isIdentifier(node.expression)) {
      const target = checker.getSymbolAtLocation(node.expression)?.declarations?.find(item => declarations.has(item))
      if (target) edge(fileKey(source), declarations.get(target), 'Exports', 'Semantic')
    } else if (ts.isTypeReferenceNode(node)) {
      let symbol = checker.getSymbolAtLocation(node.typeName)
      if (symbol && (symbol.flags & ts.SymbolFlags.Alias)) symbol = checker.getAliasedSymbol(symbol)
      const target = symbol?.declarations?.find(item => declarations.has(item))
      const from = owner(node, source)
      if (target && from !== declarations.get(target)) edge(from, declarations.get(target), 'References', 'Semantic')
    } else if (ts.isCallExpression(node)) {
      extractCall(node, source)
    }
    if (declarations.has(node) && node.modifiers?.some(modifier => modifier.kind === ts.SyntaxKind.ExportKeyword)) {
      edge(fileKey(source), declarations.get(node), 'Exports', 'Syntax')
    }
  })
}

process.stdout.write(JSON.stringify({ nodes, edges, calls, syntaxErrors: [...syntaxErrors], limitations: [...limitations] }))
