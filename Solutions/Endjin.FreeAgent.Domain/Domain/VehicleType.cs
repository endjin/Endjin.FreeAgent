// <copyright file="VehicleType.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the type of vehicle used for mileage expenses.
/// </summary>
public enum VehicleType
{
    /// <summary>
    /// A car vehicle.
    /// </summary>
    Car,

    /// <summary>
    /// A motorcycle vehicle.
    /// </summary>
    Motorcycle,

    /// <summary>
    /// A bicycle.
    /// </summary>
    Bicycle,

    /// <summary>
    /// A value that this version of the library does not recognise. It is read, but cannot be sent to FreeAgent.
    /// </summary>
    Unknown = -1,
}
