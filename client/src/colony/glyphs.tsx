/** Engraved marks for structures and stock. One line weight, drawn on a 24 grid like the shared icons. */
const paths: Record<string, string> = {
  mine: 'M3 20h18M6 20l4-12h4l4 12M8.4 13h7.2M12 8V3M9 5.5L12 3l3 2.5M10.8 20v-3.4h2.4V20',
  refinery: 'M3 20h18M5 20V10a3 3 0 016 0v10M5 13h6M14 20V6h5v14M14 10h5M16.5 6V3M11 16h3',
  depot: 'M3 20h18M4.5 20V9.5L12 5l7.5 4.5V20M8 20v-7h8v7M8 16.5h8M12 13v7',
  shipyard: 'M3 20h18M5 20V5h11M5 8.5L9 5M14 5v4M10.5 13.5L14 9l3.5 4.5L16 17h-4zM19 20v-7',
  sensor: 'M3 20h18M12 20v-6M8.5 20l3.5-6 3.5 6M5.5 6a9.5 9.5 0 0013 0L12 14zM12 8.6V4M12 3.4v.2',
  spire: 'M3 20h18M9 20l2-13h2l2 13M12 7V3M7.5 11.5h9M8.8 16h6.4M5.5 5.5a8 8 0 000 5M18.5 5.5a8 8 0 010 5',
  alloy: 'M4 16l3-6h10l3 6zM7 10l2.4 6M17 10l-2.4 6M9.5 7h5',
  propellant: 'M12 3.5c3.6 4.4 5.6 7.3 5.6 10.1A5.6 5.6 0 0112 19.5a5.6 5.6 0 01-5.6-5.9C6.4 10.8 8.4 7.9 12 3.5zM9.6 14.2a2.6 2.6 0 002.2 2.5',
};
export const StructureGlyph = ({ structure, size = 28 }: { structure: string; size?: number }) => (
  <svg class="structure-glyph" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.35" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d={paths[structure] ?? ''} /></svg>
);
export const StockGlyph = ({ kind, size = 18 }: { kind: 'alloy' | 'propellant'; size?: number }) => <StructureGlyph structure={kind} size={size} />;
