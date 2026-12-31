'use strict'
const test = require('node:test')
const assert = require('node:assert/strict')
const {sidecarOptions} = require('../policy.cjs')

test('the first interactive sign-in can display a native window while smoke stays hidden', () => {
    for (const smoke of [false, true]) {
        const options = sidecarOptions('native', smoke)
        assert.equal(options.windowsHide, smoke)
        assert.equal(options.cwd, 'native')
        assert.equal(options.shell, false)
        assert.deepEqual(options.stdio, ['pipe', 'pipe', 'ignore'])
    }
})
