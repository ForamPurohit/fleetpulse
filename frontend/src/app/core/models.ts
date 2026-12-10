export interface VehicleLive {
  id: string; code: string; name: string; driverName: string;
  lat: number; lng: number; speedKph: number; heading: number; at: string;
}
export interface Alert { id: number; vehicleId: string; vehicleCode: string; type: string; message: string; at: string; }
export interface Shipment {
  id: string; trackingCode: string; customerName: string; destinationName: string;
  destLat: number; destLng: number; vehicleId: string | null;
  status: 'Scheduled' | 'InTransit' | 'Delayed' | 'Delivered';
  promisedBy: string; estimatedArrival: string | null; deliveredAt: string | null;
}
export interface Geofence { id: string; name: string; kind: 'Depot' | 'Customer' | 'Restricted'; coordinates: [number, number][]; }
export interface TrailPoint { lat: number; lng: number; speedKph: number; heading: number; recordedAt: string; }
export interface NearbyVehicle { id: string; code: string; name: string; driverName: string; distanceKm: number; }
export interface PublicTracking {
  trackingCode: string; customerName: string; destinationName: string; status: Shipment['status'];
  promisedBy: string; estimatedArrival: string | null; deliveredAt: string | null;
  approximateLocation: { lat: number; lng: number } | null;
}
export interface DriverScorecard {
  vehicleId: string; code: string; driverName: string;
  distanceKm: number; maxSpeedKph: number; drivingMinutes: number; idleMinutes: number; speedingMinutes: number;
  safetyAlerts: number; score: number; rating: string; notes: string[];
}
