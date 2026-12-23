namespace Endjin.FreeAgent.Domain;

/// <summary>
/// Represents the sales tax registration status for a sales tax period.
/// </summary>
public enum SalesTaxRegistrationStatus
{
    /// <summary>
    /// Indicates the entity is not registered for sales tax.
    /// </summary>
    NotRegistered,

    /// <summary>
    /// Indicates the entity is registered for sales tax.
    /// </summary>
    Registered,

    /// <summary>
    /// Indicates the entity has applied for registration but is not registered yet.
    /// </summary>
    RegistrationAppliedFor,

    /// <summary>
    /// Indicates the entity was registered for sales tax but no longer is.
    /// </summary>
    Deregistered,

    /// <summary>
    /// A value that this version of the library does not recognise. It is read, but cannot be sent to FreeAgent.
    /// </summary>
    Unknown = -1,
}
