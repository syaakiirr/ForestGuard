import { useEffect, useMemo, useRef, useState } from 'react'
import L from 'leaflet'
import '@geoman-io/leaflet-geoman-free'
import { GeoJSON, LayersControl, MapContainer, TileLayer, useMap } from 'react-leaflet'
import type { FC, Geo } from './api'

// Pahang extent (EPSG:4326)
export const PAHANG_BOUNDS: L.LatLngBoundsExpression = [[2.45, 101.33], [4.8, 103.65]]

export interface MapLayer {
  id: string
  name?: string
  data: FC<any> | null | undefined
  style?: (p: any) => L.PathOptions
  popup?: (p: any) => string
  onClick?: (p: any) => void
  points?: boolean // render polygons as centroid circles when zoomed out (small features)
}

export const styles = {
  state: { color: '#1c2420', weight: 1.5, fill: false, dashArray: '4 4' } as L.PathOptions,
  permit: (p: any): L.PathOptions => ({
    color: p?.status === 'Active' ? '#1f4d3a' : '#45505a', weight: 2, fillColor: '#1f4d3a',
    fillOpacity: p?.status === 'Active' ? 0.12 : 0.04, dashArray: p?.status === 'Active' ? undefined : '6 4',
  }),
  zone: (p: any): L.PathOptions => ({ color: p?.isProtected ? '#7a4d00' : '#2f6b4f', weight: 1, fillOpacity: p?.isProtected ? 0.15 : 0.06, fillColor: p?.isProtected ? '#b07a1f' : '#2f6b4f' }),
  change: (p: any): L.PathOptions => ({ color: p?.permitMatch === 'WithinActivePermit' ? '#1f4d3a' : '#a63a17', weight: 2, fillOpacity: 0.35, fillColor: p?.permitMatch === 'WithinActivePermit' ? '#1f4d3a' : '#d9532a' }),
  tile: (p: any): L.PathOptions => {
    const c: Record<string, string> = { Completed: '#1f4d3a', AwaitingImagery: '#b07a1f', NeverProcessed: '#9aa3a0', Failed: '#a63a17' }
    return { color: '#5d6762', weight: 0.5, fillColor: p?.pending ? '#4a6fa5' : c[p?.lastStatus] ?? '#9aa3a0', fillOpacity: p?.pending ? 0.35 : 0.25 }
  },
  draft: { color: '#7a4d00', weight: 2, dashArray: '5 4', fillOpacity: 0.1 } as L.PathOptions,
}

function geoBounds(data: FC | Geo | null | undefined) {
  if (!data) return null
  try {
    const b = L.geoJSON(data as any).getBounds()
    return b.isValid() ? b : null
  } catch { return null }
}

function Fit({ target, maxZoom = 15 }: { target?: FC | Geo | null; maxZoom?: number }) {
  const map = useMap()
  const key = useMemo(() => (target ? JSON.stringify(geoBounds(target)?.toBBoxString() ?? '') : ''), [target])
  useEffect(() => {
    const b = geoBounds(target)
    if (b) map.fitBounds(b, { padding: [24, 24], maxZoom })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])
  return null
}

function Basemaps() {
  return (
    <LayersControl position="topright">
      <LayersControl.BaseLayer checked name="Peta jalan (OpenStreetMap)">
        <TileLayer url="https://tile.openstreetmap.org/{z}/{x}/{y}.png" maxZoom={19} attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>' />
      </LayersControl.BaseLayer>
      <LayersControl.BaseLayer name="Imej satelit (Esri)">
        <TileLayer url="https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}" maxZoom={19} attribution="Imej &copy; Esri, Maxar, Earthstar Geographics" />
      </LayersControl.BaseLayer>
    </LayersControl>
  )
}

function DataLayer({ layer }: { layer: MapLayer }) {
  const key = useMemo(() => layer.id + ':' + (layer.data ? layer.data.features.length + ':' + JSON.stringify(layer.data.features[0]?.properties ?? {}).length : 0), [layer.id, layer.data])
  const data = useMemo(() => {
    if (!layer.data || !layer.points) return layer.data
    // Small features (e.g. 0.5 ha clearings) are invisible at state scale: draw them as centroid markers.
    return {
      ...layer.data,
      features: layer.data.features.map((f) => {
        const c = L.geoJSON(f.geometry as any).getBounds().getCenter()
        return { ...f, geometry: { type: 'Point', coordinates: [c.lng, c.lat] } as Geo }
      }),
    }
  }, [layer.data, layer.points])
  if (!data || data.features.length === 0) return null
  return (
    <GeoJSON
      key={key}
      data={data as any}
      pointToLayer={(f, latlng) => L.circleMarker(latlng, { radius: 7, ...(layer.style?.(f.properties) ?? {}) })}
      style={(f) => layer.style?.(f?.properties) ?? {}}
      onEachFeature={(f, l) => {
        if (layer.popup) l.bindPopup(layer.popup(f.properties))
        if (layer.onClick) l.on('click', () => layer.onClick!(f.properties))
      }}
    />
  )
}

export function MapView({ layers, fitTo, height = '100%', className = '', label }: {
  layers: MapLayer[]; fitTo?: FC | Geo | null; height?: string; className?: string; label: string
}) {
  return (
    <div className={`overflow-hidden rounded border border-line ${className}`} style={{ height }} role="region" aria-label={label}>
      <MapContainer bounds={PAHANG_BOUNDS} style={{ height: '100%', width: '100%' }} scrollWheelZoom>
        <Basemaps />
        {layers.map((l) => <DataLayer key={l.id} layer={l} />)}
        <Fit target={fitTo} />
      </MapContainer>
    </div>
  )
}

function DrawControl({ value, onChange }: { value: Geo | null; onChange: (g: Geo | null) => void }) {
  const map = useMap()
  const group = useRef<L.FeatureGroup>(L.featureGroup())
  const cb = useRef(onChange)
  cb.current = onChange

  useEffect(() => {
    const g = group.current
    g.addTo(map)
    map.pm.setGlobalOptions({ layerGroup: g, snappable: true, allowSelfIntersection: false } as any)
    map.pm.addControls({
      position: 'topleft', drawMarker: false, drawCircleMarker: false, drawPolyline: false, drawCircle: false, drawText: false,
      drawRectangle: true, drawPolygon: true, editMode: true, dragMode: false, cutPolygon: false, removalMode: true, rotateMode: false,
    })
    map.pm.setLang('en')
    const emit = () => {
      const polys: GeoJSON.Polygon[] = []
      g.eachLayer((l: any) => {
        const gj = l.toGeoJSON?.()
        if (!gj) return
        if (gj.geometry.type === 'Polygon') polys.push(gj.geometry)
        if (gj.geometry.type === 'MultiPolygon') gj.geometry.coordinates.forEach((c: any) => polys.push({ type: 'Polygon', coordinates: c }))
      })
      cb.current(polys.length === 0 ? null : polys.length === 1 ? polys[0] : { type: 'MultiPolygon', coordinates: polys.map((p) => p.coordinates) })
    }
    const wire = (l: any) => { l.on('pm:edit', emit); l.on('pm:remove', emit) }
    map.on('pm:create', (e: any) => { wire(e.layer); emit() })
    map.on('pm:remove', emit)
    return () => {
      map.pm.removeControls()
      map.off('pm:create')
      map.off('pm:remove')
      g.remove()
    }
  }, [map])

  // Load an existing value once (editing a draft).
  const loaded = useRef(false)
  useEffect(() => {
    if (loaded.current || !value) return
    loaded.current = true
    const g = group.current
    L.geoJSON(value as any, { style: styles.draft }).eachLayer((l: any) => {
      g.addLayer(l)
      l.on('pm:edit', () => {
        const gj = (g.toGeoJSON() as any).features.map((f: any) => f.geometry)
        onChange(gj.length === 1 ? gj[0] : { type: 'MultiPolygon', coordinates: gj.flatMap((x: any) => (x.type === 'Polygon' ? [x.coordinates] : x.coordinates)) })
      })
    })
  }, [value, onChange])
  return null
}

/** Map with polygon drawing (Leaflet-Geoman, MIT). Server re-validates every geometry. */
export function DrawMap({ value, onChange, layers = [], height = '480px', label }: {
  value: Geo | null; onChange: (g: Geo | null) => void; layers?: MapLayer[]; height?: string; label: string
}) {
  const [initial] = useState(value)
  return (
    <div className="overflow-hidden rounded border border-line" style={{ height }} role="region" aria-label={label}>
      <MapContainer bounds={PAHANG_BOUNDS} style={{ height: '100%', width: '100%' }}>
        <Basemaps />
        {layers.map((l) => <DataLayer key={l.id} layer={l} />)}
        <DrawControl value={value} onChange={onChange} />
        <Fit target={initial} />
      </MapContainer>
    </div>
  )
}
