SELECT TOP 4
    f.FlightID,
    f.FlightNumber,
    al.AirlineName,
    dep.City AS DepartureCity,
    arr.City AS ArrivalCity,
    f.DepartureTime,
    f.ArrivalTime,
    f.Price,
    f.TotalSeats,
    f.AvailableSeats,
    f.Status
FROM Flights f
INNER JOIN Airlines al
    ON f.AirlineID = al.AirlineID
INNER JOIN Airports dep
    ON f.DepartureAirportID = dep.AirportID
INNER JOIN Airports arr
    ON f.ArrivalAirportID = arr.AirportID
ORDER BY f.DepartureTime DESC;