// Política del documento aislado de render, no de la aplicación web.
export const rendererCsp = "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";

export function mermaidConfig(maxTextSize) {
  if (!Number.isSafeInteger(maxTextSize) || maxTextSize < 1) {
    throw new RangeError('El límite de tamaño de Mermaid debe ser un entero positivo.');
  }

  return {
    startOnLoad: false,
    securityLevel: 'strict',
    htmlLabels: false,
    maxTextSize,
    suppressErrorRendering: true,
    logLevel: 'fatal',
    secure: [
      'secure', 'securityLevel', 'startOnLoad', 'maxTextSize', 'maxEdges',
      'htmlLabels', 'flowchart.htmlLabels', 'suppressErrorRendering', 'logLevel',
      'dompurifyConfig', 'themeCSS', 'fontFamily', 'altFontFamily',
    ],
  };
}
