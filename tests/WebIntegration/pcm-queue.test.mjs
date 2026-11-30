import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import vm from "node:vm";

const file = new URL("../../unity-host/Assets/StreamingAssets/notamorph-pcm.js", import.meta.url);
function queue(capacity) {
    let Processor;
    const reports = [];
    vm.runInNewContext(readFileSync(file, "utf8"), {
        AudioWorkletProcessor: class { port = {postMessage: message => reports.push(message)}; },
        registerProcessor: (_, cls) => { Processor = cls; }
    });
    const node = new Processor({processorOptions: {capacity}});
    const send = (type, data = {}) => node.port.onmessage({data: {type, epoch: 1, ...data}});
    send("reset");
    function push(values) {
        send("block", {pcm: Float32Array.from(values.flatMap(x => [x, -x]))});
    }
    function render(n) {
        const left = new Float32Array(n), right = new Float32Array(n);
        node.process([], [[left, right]]);
        assert.deepEqual(Array.from(right, x => Math.abs(x)), Array.from(left));
        return Array.from(left);
    }
    return {send, push, render, reports};
}

test("stereo frames cross message and render boundaries without a skip", () => {
    const q = queue(10);
    q.push([1,2,3]);
    assert.deepEqual(q.render(2), [0,0]);
    q.push([4,5,6,7]);
    assert.deepEqual(q.render(4), [1,2,3,4]);
    q.send("drain");
    assert.deepEqual(q.render(5), [5,6,7,0,0]);
    assert.equal(q.reports.at(-1).consumed, 7);
    assert.equal(q.reports.at(-1).underruns, 0);
    assert.equal(q.reports.at(-1).drained, true);
    q.send("play");
    q.push([8,9]);
    q.send("drain");
    assert.deepEqual(q.render(2), [8,9]);
});

test("one underrun per starvation period and stale epochs are ignored", () => {
    const q = queue(8);
    q.push([1,2,3,4]);
    assert.deepEqual(q.render(5), [1,2,3,4,0]);
    q.render(8);
    assert.equal(q.reports.at(-1).underruns, 1);
    q.push([5,6,7,8]);
    assert.deepEqual(q.render(2), [5,6]);
    q.send("reset", {epoch: 2});
    q.push([20,21,22,23]);
    assert.deepEqual(q.render(4), [0,0,0,0]);
});

test("overflow reports failure before wrapping unread PCM", () => {
    const q = queue(4);
    q.push([1,2,3,4]);
    q.push([5]);
    assert.match(q.reports.at(-1).error, /overflow/);
    assert.deepEqual(q.render(4), [0,0,0,0]);
});

test("a repeated play command keeps consuming an already playing partial block", () => {
    const q = queue(10);
    q.push([1,2,3,4,5,6,7]);
    assert.deepEqual(q.render(4), [1,2,3,4]);
    q.send("play");
    assert.deepEqual(q.render(2), [5,6]);
});
