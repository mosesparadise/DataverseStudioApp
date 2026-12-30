import assert from 'node:assert/strict';
import {test} from 'node:test';
import {sessionExpiry} from '../src/sessionExpiry.ts';

function fixture(t) {
    t.mock.timers.enable({apis: ['Date', 'setTimeout'], now: 100000});
    const now = () => ({wall: Date.now(), monotonic: Date.now() - 90000});
    const cleared = t.mock.fn();
    const expiry = sessionExpiry(cleared, now);
    return {expiry, cleared, now, tick: ms => t.mock.timers.tick(ms)};
}

test('the foreground timeout includes time in transit and terminates in-flight work once', t => {
    const {expiry, cleared, now, tick} = fixture(t);
    const started = now();
    tick(250);
    assert.equal(expiry.accept(started, 1000), true);
    tick(749);
    assert.equal(expiry.signal.aborted, false);
    const recheck = now();
    tick(1);
    assert.equal(expiry.signal.aborted, true);
    assert.equal(cleared.mock.callCount(), 1);
    assert.equal(expiry.accept(recheck, 5000), false);
    tick(10000);
    assert.equal(cleared.mock.callCount(), 1);
});

test('resume and late responses check both clocks before accepting more data', () => {
    for (const resumed of [{wall: 2100, monotonic: 10}, {wall: -100, monotonic: 1010}]) {
        let time = {wall: 1100, monotonic: 10}, cleared = 0;
        const expiry = sessionExpiry(() => cleared++, () => time);
        assert.equal(expiry.accept(time, 1000), true);
        time = resumed;
        assert.equal(expiry.expired(), true);
        assert.equal(expiry.accept(time, 1000), false);
        assert.equal(cleared, 1);
    }
});

test('a refresh replaces the timer and unmount cancels it', t => {
    const {expiry, cleared, now, tick} = fixture(t);
    expiry.accept(now(), 1000);
    tick(500);
    expiry.accept(now(), 1500);
    tick(500);
    assert.equal(cleared.mock.callCount(), 0);
    expiry.dispose();
    tick(1500);
    assert.equal(cleared.mock.callCount(), 0);
});

test('sessions without usable time remaining stay closed', t => {
    const {now, tick} = fixture(t);
    const started = now();
    tick(100);
    for (const ttl of [undefined, NaN, Infinity, 0, -1, 100]) {
        const expiry = sessionExpiry(() => {}, now);
        assert.equal(expiry.accept(started, ttl), false);
        assert.equal(expiry.signal.aborted, true);
    }
});
