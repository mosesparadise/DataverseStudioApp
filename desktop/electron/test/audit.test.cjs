'use strict'
const test = require('node:test')
const assert = require('node:assert/strict')
const {requestJSON} = require('../policy.cjs')
const scope = 'a2f1599d-e12b-4e76-bb3b-f99acd513304'
const call = body => requestJSON({id: 4, action: 'audit', body: {scope, ...body}}, false)
test('AE33-02 reveal all is bound to one event and takes no client-selected fields or approval', () => {
    const body = {op:'revealAll',searchId:scope,eventId:'47bace62-2f70-47d8-baa1-128ded81b911'}
    assert.deepEqual(JSON.parse(call(body)).body,{scope,...body})
    for (const extra of [{field:'name'}, {fields:['name']}, {approved:true}, {eventIds:[scope]},
        {searchId:undefined}, {eventId:undefined}, {eventId:'not-an-id'}, {eventId:null},
        {searchId:'00000000-0000-0000-0000-000000000000'}, {eventId:'00000000-0000-0000-0000-000000000000'}]) {
        assert.equal(call({...body,...extra}),undefined)
    }
    assert.equal(requestJSON({id:1,action:'audit',body:{scope,...body}},true),undefined)
})
test('AE32-01 comparison pins accept only an optional boolean changed filter', () => {
    const pin = {op:'pinComparison',searchId:scope}
    assert.ok(call(pin))
    for (const changedOnly of [true,false]) assert.ok(call({...pin,changedOnly}))
    for (const changedOnly of ['true',1,null,{}]) assert.equal(call({...pin,changedOnly}),undefined)
    assert.equal(call({...pin,op:'next',changedOnly:true}),undefined)
})
test('only typed audit requests with host scope cross the bridge', () => {
    const query = {from:'2026-09-23T00:00:00Z',to:'2026-09-23T04:00:00Z',operation:3}
    assert.ok(call({op:'start',query}))
    assert.ok(call({op:'settings',settings:{hidden:['account.name'],visible:[],reveal:'never',autoTrace:false}}))
    assert.ok(call({op:'preview',searchId:scope,eventIds:[scope],format:'Excel',profile:'standard'}))
    for (const body of [{op:'state',scope:''},{op:'start',query:{...query,token:'test'}},
        {op:'start',query:{...query,table:{}}},{op:'export',path:'report.pdf'},
        {op:'settings',settings:{visible:[{}]}},{op:'__proto__'},{op:'mask',eventIds:[]},
        {op:'next',searchId:'not an id'},{op:'preview',eventIds:Array(21).fill(scope)}])
        assert.equal(call(body),undefined)
    assert.equal(requestJSON({id:4,action:'audit',body:{scope,op:'state'}},true),undefined)
})
