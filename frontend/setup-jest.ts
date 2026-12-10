import 'jest-preset-angular/setup-jest';

// jsdom implements SVG elements but not SVG geometry. Leaflet only checks that createSVGRect exists
// before choosing its SVG renderer for polygons and polylines, so a stub is enough for unit tests.
if (!('createSVGRect' in SVGSVGElement.prototype)) {
  Object.defineProperty(SVGSVGElement.prototype, 'createSVGRect', { value: () => ({ x: 0, y: 0, width: 0, height: 0 }) });
}
