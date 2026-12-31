// Google Maps integration for Station Registration (location picker), Station Details
// (single-station viewer), and the Stations Map fleet overview. All three share this
// one file so there's a single place to maintain the marker/geocoding behavior.

// ---- Interactive picker (Create/Edit) ----
// Click the map or drag the marker to set coordinates; reverse-geocodes to fill the
// address field. Manually typing lat/lng also re-centers the marker (two-way sync).
function initStationPickerMap(config) {
    const { mapElementId, latInputId, lngInputId, addressInputId, defaultLat, defaultLng } = config;

    const latInput = document.getElementById(latInputId);
    const lngInput = document.getElementById(lngInputId);
    const addressInput = document.getElementById(addressInputId);

    const hasExisting = latInput.value && lngInput.value;
    const startLat = parseFloat(latInput.value) || defaultLat;
    const startLng = parseFloat(lngInput.value) || defaultLng;

    const map = new google.maps.Map(document.getElementById(mapElementId), {
        center: { lat: startLat, lng: startLng },
        zoom: hasExisting ? 15 : 6,
    });

    const marker = new google.maps.Marker({
        position: { lat: startLat, lng: startLng },
        map: map,
        draggable: true,
        title: 'Drag to adjust, or click anywhere on the map',
    });

    const geocoder = new google.maps.Geocoder();

    function setCoordinates(lat, lng) {
        latInput.value = lat.toFixed(6);
        lngInput.value = lng.toFixed(6);
    }

    function reverseGeocode(lat, lng) {
        if (!addressInput) return;
        geocoder.geocode({ location: { lat, lng } }, function (results, status) {
            if (status === 'OK' && results[0]) {
                addressInput.value = results[0].formatted_address;
            }
        });
    }

    marker.addListener('dragend', function () {
        const pos = marker.getPosition();
        setCoordinates(pos.lat(), pos.lng());
        reverseGeocode(pos.lat(), pos.lng());
    });

    map.addListener('click', function (e) {
        marker.setPosition(e.latLng);
        map.panTo(e.latLng);
        setCoordinates(e.latLng.lat(), e.latLng.lng());
        reverseGeocode(e.latLng.lat(), e.latLng.lng());
    });

    // Search-by-address box (forward geocoding) — optional, only wired if present.
    const searchBtn = document.getElementById('geocodeSearchBtn');
    const searchInput = document.getElementById('geocodeSearchInput');
    searchBtn?.addEventListener('click', function () {
        const query = searchInput.value.trim();
        if (!query) return;
        geocoder.geocode({ address: query }, function (results, status) {
            if (status === 'OK' && results[0]) {
                const loc = results[0].geometry.location;
                map.setCenter(loc);
                map.setZoom(16);
                marker.setPosition(loc);
                setCoordinates(loc.lat(), loc.lng());
                if (addressInput) addressInput.value = results[0].formatted_address;
            } else {
                alert('Location not found for that search. Try a different address, or click the map directly.');
            }
        });
    });
    searchInput?.addEventListener('keydown', function (e) {
        if (e.key === 'Enter') { e.preventDefault(); searchBtn?.click(); }
    });

    // Manually editing the coordinate fields re-centers the marker too.
    function syncFromInputs() {
        const lat = parseFloat(latInput.value);
        const lng = parseFloat(lngInput.value);
        if (!isNaN(lat) && !isNaN(lng)) {
            const pos = { lat, lng };
            marker.setPosition(pos);
            map.setCenter(pos);
        }
    }
    latInput.addEventListener('change', syncFromInputs);
    lngInput.addEventListener('change', syncFromInputs);
}

// ---- Read-only single-station viewer (Details) ----
function initStationViewerMap(mapElementId, lat, lng, title) {
    const map = new google.maps.Map(document.getElementById(mapElementId), {
        center: { lat, lng },
        zoom: 15,
    });
    new google.maps.Marker({ position: { lat, lng }, map: map, title: title });
}

// ---- Fleet overview (all stations at once, for operational monitoring) ----
function initFleetMap(mapElementId, stations) {
    const map = new google.maps.Map(document.getElementById(mapElementId), {
        zoom: 6,
        center: { lat: 9.03, lng: 38.74 }, // fallback center if no stations have coordinates yet
    });

    if (stations.length === 0) return;

    const bounds = new google.maps.LatLngBounds();
    const infoWindow = new google.maps.InfoWindow();

    stations.forEach(function (s) {
        const position = { lat: s.lat, lng: s.lng };
        const marker = new google.maps.Marker({ position, map, title: s.name });
        marker.addListener('click', function () {
            infoWindow.setContent(
                '<strong>' + s.name + '</strong><br>' + (s.address || '') +
                '<br><a href="' + s.detailsUrl + '">View Station</a>'
            );
            infoWindow.open(map, marker);
        });
        bounds.extend(position);
    });

    if (stations.length > 1) {
        map.fitBounds(bounds);
    } else {
        map.setCenter({ lat: stations[0].lat, lng: stations[0].lng });
        map.setZoom(15);
    }
}
