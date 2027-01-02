// Runs the portrait-matting model (MODNet) on this device, away from the page's own thread. It is handed the
// picture ready for the model (Core's Matting.cs) and answers with the model's own numbers.
import * as ort from '../vision/ort.wasm.min.mjs';

ort.env.wasm.numThreads = 1;                       // more needs the page cut off from every other site
ort.env.wasm.wasmPaths = new URL('../vision/', import.meta.url).href;
let session = null;

self.onmessage = async ({ data: { input, width, height } }) => {
  try {
    session ??= await ort.InferenceSession.create(new URL('../vision/modnet.onnx', import.meta.url).href, { graphOptimizationLevel: 'all' });
    const tensor = new ort.Tensor('float32', new Float32Array(input), [1, 3, height, width]);
    const answer = await session.run({ [session.inputNames[0]]: tensor });
    const matte = answer[session.outputNames[0]].data.slice().buffer;
    self.postMessage({ matte }, [matte]);
  } catch (e) {
    self.postMessage({ error: e?.message ?? String(e) });
  }
};
