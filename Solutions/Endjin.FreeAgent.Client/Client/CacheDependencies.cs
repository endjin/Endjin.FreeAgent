// <copyright file="CacheDependencies.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Says, for each resource class, which other classes' cached data its writes change, so that
/// invalidating its <see cref="CacheGeneration"/> also invalidates theirs.
/// </summary>
/// <remarks>
/// <para>
/// The links are not followed further: invalidating a dependent does not invalidate its own dependents,
/// because nothing was written through its class. Each entry therefore lists every class the writes
/// change; a statement upload, for example, lists bank transactions, bank accounts, explanations and the
/// ledger-derived classes itself.
/// </para>
/// <para>
/// A contact's account balance (<c>Contact.AccountBalance</c>) is what it owes or is owed, so every write
/// that changes an amount due to or from a contact (Invoices, Bills, CreditNotes, CreditNoteReconciliations,
/// BankTransactionExplanations and Estimates, which converts to an invoice) invalidates Contacts. That
/// costs a contact refetch after most money writes, which is preferred to serving a stale balance.
/// </para>
/// <para>
/// The links are kept in this one table, rather than at each write, so the decisions can be read and
/// checked in one place. A link may invalidate more than a particular write needs (every Estimates write
/// invalidates Invoices, not only <c>ConvertToInvoiceAsync</c>); that costs a refetch, never a stale read.
/// </para>
/// <para>
/// Not linked, deliberately:
/// <list type="bullet">
/// <item><description>Bills and Expenses do not invalidate Projects: no Projects cache holds bill or expense data.</description></item>
/// <item><description>Invoices do not invalidate RecurringInvoices: an invoice write does not change a recurring profile's own fields.</description></item>
/// <item><description>Invoices, Bills and CreditNotes do not invalidate Projects: no Projects cache holds invoice, bill or billing data.</description></item>
/// <item><description>BankTransactions and BankStatementUploads do not invalidate Contacts: an unexplained transaction changes no contact's balance until it is explained, and BankTransactionExplanations is linked.</description></item>
/// <item><description>CreditNotes do not invalidate Invoices: only a reconciliation changes what an invoice owes, and CreditNoteReconciliations is linked.</description></item>
/// <item><description>Mileages and Expenses do not invalidate Contacts or Invoices: a claim is owed to a user, not a contact, until an invoice rebills it.</description></item>
/// <item><description>Marking a tax return filed or paid (VatReturns, CorporationTaxReturns, SelfAssessmentReturns, FinalAccountsReports) changes only that return's status, so it invalidates only its own class.</description></item>
/// <item><description>Notes, Properties, Webhooks, PriceListItems, InvoiceSettings, EstimateSettings and CapitalAssetTypes change nothing another class caches.</description></item>
/// <item><description>Read-only reference data (Company, CisBands, DepreciationProfiles, EcMossSalesTaxRates, EmailAddresses, SalesTaxRates, PayrollProfiles, RecurringInvoices, BankFeeds) is not linked from any write; it changes outside this client.</description></item>
/// </list>
/// </para>
/// </remarks>
internal static class CacheDependencies
{
    /// <summary>
    /// The classes whose cached data is derived from the accounting ledger: reports, accounting
    /// transactions, tax returns, and the asset and stock records that bills and invoices create or change.
    /// Every class whose writes post to the ledger invalidates all of them.
    /// </summary>
    internal static readonly Type[] LedgerDerived =
    [
        typeof(AgedDebtorsAndCreditors),
        typeof(BalanceSheetReports),
        typeof(CashFlowReports),
        typeof(ProfitAndLossReports),
        typeof(TrialBalances),
        typeof(Transactions),
        typeof(VatReturns),
        typeof(CorporationTaxReturns),
        typeof(FinalAccountsReports),
        typeof(SelfAssessmentReturns),
        typeof(CapitalAssets),
        typeof(HirePurchases),
        typeof(StockItems),
    ];

    private static readonly Dictionary<Type, Type[]> AlsoInvalidated = new()
    {
        // Deleting an attachment changes the expense, bill or explanation it was attached to.
        [typeof(Attachments)] = [typeof(Expenses), typeof(Bills), typeof(BankTransactionExplanations)],

        // A new account has an opening balance; deleting one removes its transactions.
        [typeof(BankAccounts)] = [typeof(BankTransactions), .. LedgerDerived],

        // Uploading a statement creates bank transactions, as BankTransactions uploads do.
        [typeof(BankStatementUploads)] = [typeof(BankTransactions), typeof(BankAccounts), typeof(BankTransactionExplanations), .. LedgerDerived],

        // An explanation changes its transaction's unexplained amount and embedded explanations, and a
        // payment explanation marks an invoice or bill paid, which changes the contact's account balance.
        [typeof(BankTransactionExplanations)] = [typeof(BankTransactions), typeof(Invoices), typeof(Bills), typeof(Contacts), .. LedgerDerived],

        // Creating or deleting transactions changes account balances; deleting one deletes its explanations.
        [typeof(BankTransactions)] = [typeof(BankAccounts), typeof(BankTransactionExplanations), .. LedgerDerived],

        // A bill changes what its contact is owed, which is the contact's account balance.
        [typeof(Bills)] = [typeof(Contacts), .. LedgerDerived],

        // Renaming or deleting a category changes the names and lines of the reports.
        [typeof(Categories)] = [.. LedgerDerived],

        // Projects embed their contact, the aged debtors and creditors reports name contacts, and the
        // projected monthly revenue cached by Estimates is built from contacts with active projects.
        [typeof(Contacts)] = [typeof(Projects), typeof(AgedDebtorsAndCreditors), typeof(Estimates)],

        // A reconciliation changes the credit note's and the invoice's amounts due, and so the contact's
        // account balance.
        [typeof(CreditNoteReconciliations)] = [typeof(CreditNotes), typeof(Invoices), typeof(Contacts), .. LedgerDerived],

        // A credit note changes what its contact owes, which is the contact's account balance.
        [typeof(CreditNotes)] = [typeof(Contacts), .. LedgerDerived],

        // Estimate items are part of their estimate.
        [typeof(EstimateItems)] = [typeof(Estimates)],

        // ConvertToInvoiceAsync creates an invoice, which posts to the ledger and changes what the contact owes.
        [typeof(Estimates)] = [typeof(Invoices), typeof(Contacts), .. LedgerDerived],

        // Mileage claims are expenses.
        [typeof(Expenses)] = [typeof(Mileages), .. LedgerDerived],

        // ConvertToCreditNoteAsync creates a credit note. An invoice that includes timeslips, expenses or
        // mileage marks them billed (Timeslip.BilledOnInvoice, Expense.RebilledOnInvoice), one created from
        // an estimate marks it invoiced, and every invoice changes its contact's account balance.
        [typeof(Invoices)] = [typeof(CreditNotes), typeof(Timeslips), typeof(Expenses), typeof(Mileages), typeof(Estimates), typeof(Contacts), .. LedgerDerived],

        [typeof(JournalSets)] = [.. LedgerDerived],

        [typeof(Mileages)] = [typeof(Expenses), .. LedgerDerived],

        [typeof(OpeningBalances)] = [.. LedgerDerived],

        // Marking a payroll payment paid or unpaid posts to the ledger.
        [typeof(Payroll)] = [.. LedgerDerived],

        // Deleting a project deletes its tasks and timeslips, and the projected monthly revenue cached by
        // Estimates is built from projects. Creating, completing or deleting a project changes which contacts
        // have active projects, which Contacts.GetAllWithActiveProjectsAsync caches and Projects and Estimates
        // join on.
        [typeof(Projects)] = [typeof(Tasks), typeof(Timeslips), typeof(Estimates), typeof(Contacts)],

        // Sales tax periods decide how VAT is calculated.
        [typeof(SalesTaxPeriods)] = [.. LedgerDerived],

        // Projects' activity details are built from tasks, timeslips and users.
        [typeof(Tasks)] = [typeof(Projects)],
        [typeof(Timeslips)] = [typeof(Projects)],
        [typeof(Users)] = [typeof(Projects)],
    };

    /// <summary>
    /// Gets the classes whose cached data a write in the given class changes, other than the class itself.
    /// </summary>
    /// <param name="resource">The resource class that writes.</param>
    /// <returns>The classes to invalidate as well, or an empty list.</returns>
    internal static IReadOnlyList<Type> AlsoInvalidatedBy(Type resource)
        => AlsoInvalidated.TryGetValue(resource, out Type[]? types) ? types : [];
}
