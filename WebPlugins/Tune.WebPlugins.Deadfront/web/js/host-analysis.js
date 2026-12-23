/* Promise RPC over Tune's WebView2 analysis bridge. Heavy data stays in the native host. */
export class HostAnalysisClient {
  constructor() {
    this._pending = new Map();
    this._sequence = 0;
    window.chrome.webview.addEventListener('message', (event) => {
      const message = event.data;
      if (!message || message.source !== 'tune-host' || message.type !== 'analysis') return;
      const pending = this._pending.get(message.requestId);
      if (!pending) return;
      this._pending.delete(message.requestId);
      if (message.ok) {
        pending.resolve(message.result);
      } else {
        const error = new Error(message.error || 'Host analysis failed.');
        error.cancelled = Boolean(message.cancelled);
        pending.reject(error);
      }
    });
  }

  request(method, args = {}) {
    const requestId = `deadfront-${Date.now()}-${++this._sequence}`;
    return new Promise((resolve, reject) => {
      this._pending.set(requestId, { resolve, reject });
      window.chrome.webview.postMessage({ source: 'tune-plugin', type: 'analysis', requestId, method, args });
    });
  }

  begin() { return this.request('begin'); }
  cancel(jobId) { return this.request('cancel', { jobId }); }
  release(jobId) { return this.request('release', { jobId }); }
  attachCurrent(jobId) { return this.request('attachCurrent', { jobId }); }
  resample(jobId, handle, targetSampleRate = 22050) { return this.request('resample', { jobId, handle, targetSampleRate }); }
  openModel(jobId, modelPath) { return this.request('openModel', { jobId, modelPath }); }
  infer(jobId, modelHandle, inputs) { return this.request('infer', { jobId, modelHandle, inputs }); }
  sliceChunk(jobId, sourceHandle, start, chunkFrames, border) { return this.request('sliceChunk', { jobId, sourceHandle, start, chunkFrames, border }); }
  getFloatValues(jobId, handle) { return this.request('getFloatValues', { jobId, handle }); }
  chroma(jobId, pcmHandle) { return this.request('chroma', { jobId, pcmHandle }); }
  disposeHandle(jobId, handle) { return this.request('disposeHandle', { jobId, handle }); }
}
