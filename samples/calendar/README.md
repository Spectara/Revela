# Calendar Demo Sample

Demonstrates the **Calendar plugin** with two pages:

## Pages

### Availability (Nights Mode)
- `source/availability/` — Vacation rental calendar with arrive/depart diagonals
- German labels, 12 months
- Includes a changeover booking (Aug 15: one guest departs, next arrives)

### Schedule (Days Mode)  
- `source/schedule/` — Photographer booking calendar
- Whole days booked, no arrive/depart distinction
- English labels, 6 months

## Test Data

Both pages include `.ics` files with sample bookings. The iCal data covers:
- Single day bookings
- Multi-day bookings
- Consecutive bookings (changeover day)
- Cross-year bookings (Christmas → New Year)

## Running

```powershell
Push-Location samples/calendar
dotnet run --project ../../src/Cli.Embedded -- generate all
Pop-Location
```

This runs the Calendar plugin before page rendering. It writes `calendar.json`
files below `.revela/calendar/`, then renders the availability and schedule
pages. To rebuild only that plugin data, run `generate calendar`.
