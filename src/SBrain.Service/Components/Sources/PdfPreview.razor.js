// PDF.js dibuja el PDF como datos: no se abre como documento, no se carga su módulo de JavaScript (pdf.sandbox) ni se evalúa código.
const LIBRARY = new URL('../../lib/pdfjs/', import.meta.url).href;

export async function open(canvas, url) {
    const pdfjs = await import(LIBRARY + 'pdf.min.mjs');
    pdfjs.GlobalWorkerOptions.workerSrc = LIBRARY + 'pdf.worker.min.mjs';
    const loading = pdfjs.getDocument({
        url, wasmUrl: LIBRARY, useWasm: false, isEvalSupported: false, enableXfa: false,
        disableRange: true, disableStream: true, useSystemFonts: true
    });
    return new Viewer(canvas, loading, await loading.promise);
}

class Viewer {
    #canvas;
    #loading;
    #document;
    #rendering;
    #turn = 0;

    constructor(canvas, loading, document) {
        this.#canvas = canvas;
        this.#loading = loading;
        this.#document = document;
    }

    pages() {
        return this.#document.numPages;
    }

    async show(number, zoom) {
        this.#rendering?.cancel();
        const turn = ++this.#turn;
        const page = await this.#document.getPage(number);
        if (turn !== this.#turn) {
            return; // Ya se ha pedido otra página: el lienzo es suyo.
        }
        const width = this.#canvas.parentElement.clientWidth || 600;
        const scale = width / page.getViewport({ scale: 1 }).width * zoom;
        const density = window.devicePixelRatio || 1;
        const viewport = page.getViewport({ scale: scale * density });
        this.#canvas.width = viewport.width;
        this.#canvas.height = viewport.height;
        this.#canvas.style.width = `${viewport.width / density}px`;
        this.#rendering = page.render({ canvas: this.#canvas, viewport, annotationMode: 0 });
        try {
            await this.#rendering.promise;
        } catch (error) {
            if (error?.name !== 'RenderingCancelledException') {
                throw error;
            }
        }
    }

    async dispose() {
        this.#rendering?.cancel();
        await this.#loading.destroy();
    }
}
