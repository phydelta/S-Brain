const PREFIX = 'sbrain-borrador:';

// Devuelve bytes: el servidor los lee por partes, porque un mensaje grande cerraría la conexión.
export function read(key) {
    let text = '';
    try {
        text = localStorage.getItem(PREFIX + key) ?? '';
    } catch { /* almacenamiento bloqueado */ }
    return new TextEncoder().encode(text || 'null');
}

export function write(key, draft) {
    try {
        localStorage.setItem(PREFIX + key, draft);
        return true;
    } catch {
        return false; // sin espacio o bloqueado
    }
}

export function remove(key) {
    try {
        localStorage.removeItem(PREFIX + key);
    } catch { /* almacenamiento bloqueado */ }
}
