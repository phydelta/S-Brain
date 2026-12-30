// Página al lado (UI-067): mide el contenido y convierte en «abrir al lado» el Mayús+Intro y el Mayús+clic en un enlace a una
// página, en la lectura y en el buscador rápido. Dentro del panel, los enlaces a páginas se siguen en él.
const WIDE = 900;
const PAGE = /^\/vault\/[^/]+\/page\/./;

export function create(root, dotnet) {
    let wide = false;
    let origin = null; // lo que tenía el foco antes de abrir: lo recupera al cerrar

    const call = (method, ...args) => dotnet.invokeMethodAsync(method, ...args).catch(() => { });
    const panel = () => root.querySelector(':scope > .sb-beside');
    const modal = () => document.querySelector('.modal');

    const observer = new ResizeObserver(() => {
        const now = root.clientWidth >= WIDE;
        if (now !== wide) {
            wide = now;
            call('SetWide', now);
        }
    });
    observer.observe(root);

    // Dirección de un enlace a otra página del servicio; null si no lo es o si es la abierta.
    function pageOf(link) {
        const href = link?.getAttribute('href');
        const url = href ? new URL(href, document.baseURI) : null;
        return url && url.origin === location.origin && PAGE.test(url.pathname) && url.pathname !== location.pathname ? url : null;
    }

    function scrollTo(beside, id) {
        const target = id ? beside.querySelector('#' + CSS.escape(id)) : null;
        beside.scrollTop = target ? target.getBoundingClientRect().top - beside.getBoundingClientRect().top + beside.scrollTop - 64 : 0;
        return target;
    }

    function open(event, link) {
        const url = wide ? pageOf(link) : null;
        if (!url) {
            return;
        }
        event.preventDefault();
        event.stopImmediatePropagation();
        call('OpenBeside', url.pathname.slice(1), decodeURIComponent(url.hash.slice(1)));
    }

    function onClick(event) {
        if (event.button !== 0 || event.ctrlKey || event.metaKey || event.altKey || !(event.target instanceof Element)) {
            return;
        }
        const link = event.target.closest('a');
        if (!link || link.hasAttribute('data-sb-main') || !(root.contains(link) || link.closest('.sb-palette'))) {
            return;
        }
        // Anclas y notas al pie del panel: se buscan en él, no en la página principal.
        const beside = panel();
        const href = link.getAttribute('href');
        if (beside?.contains(link) && href?.startsWith('#')) {
            event.preventDefault();
            event.stopImmediatePropagation();
            const target = scrollTo(beside, decodeURIComponent(href.slice(1)));
            (target?.matches('a[href], [tabindex]') ? target : beside).focus({ preventScroll: true });
            return;
        }
        if (event.shiftKey || beside?.contains(link) || event.target.closest('[data-sb-beside]')) {
            open(event, link);
        }
    }

    // En el buscador el foco está en el campo: el elemento elegido es el de aria-activedescendant.
    function onKeyDown(event) {
        if (event.key === 'Enter' && event.shiftKey && !event.isComposing && event.target instanceof Element && event.target.closest('.sb-palette')) {
            open(event, document.getElementById(event.target.getAttribute('aria-activedescendant')));
        }
    }

    // En la ventana y en la fase de captura: antes que Blazor, que escucha en el documento.
    window.addEventListener('click', onClick, true);
    window.addEventListener('keydown', onKeyDown, true);

    return {
        /** Lleva el foco al panel y lo desplaza al principio o a la sección del enlace. */
        async reveal(section) {
            // El buscador retiene el foco hasta que se quita del todo y entonces lo devuelve: hay que esperarlo.
            for (let i = 0; i < 40 && modal(); i++) {
                await new Promise(resolve => setTimeout(resolve, 25));
            }
            const beside = panel();
            if (!beside) {
                return;
            }
            // Al seguir un enlace del panel el foco se pierde con él: se conserva el origen.
            const active = document.activeElement;
            if (active && active !== document.body && !beside.contains(active)) {
                origin = active;
            }
            beside.focus({ preventScroll: true });
            scrollTo(beside, section);
        },
        /** Devuelve el foco si se ha perdido al cerrar el panel. */
        restore() {
            if (!document.activeElement || document.activeElement === document.body) {
                const target = origin?.isConnected && origin !== document.body ? origin : document.getElementById('contenido');
                target?.focus({ preventScroll: true });
            }
            origin = null;
        },
        dispose() {
            observer.disconnect();
            window.removeEventListener('click', onClick, true);
            window.removeEventListener('keydown', onKeyDown, true);
        }
    };
}
