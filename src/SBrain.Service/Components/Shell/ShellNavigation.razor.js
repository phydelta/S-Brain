// Deja a la vista la página abierta en un árbol largo, sin mover nada si ya se ve.
export function reveal(nav) {
    nav?.querySelector?.('[aria-current="page"]:not(.nav-link)')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
}
