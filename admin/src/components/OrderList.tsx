import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { cancelledRefundedPrompt, deleteAdminOrder, listAdminOrders, setCancelledRefunded, updateOrderStatus } from '../api/orders';
import { ApiClientError } from '../api/client';
import type { AdminOrderListItem, OrderStatus } from '../types';
import { formatMoney, parseApiDate } from '../utils/format';
import { downloadExcel, type ExcelColumn } from '../utils/exportExcel';
import { RowActionsMenu } from './RowActionsMenu';
import { confirmDialog } from './AppDialog';
import { PlatformIcons } from './PlatformIcons';

interface OrderListProps {
  title: string;
  subtitle: string;
  /** Which orders from the full admin order list this page should show. */
  filter: (order: AdminOrderListItem) => boolean;
  /** Physical orders have a delivery date/address worth a column; digital-only orders don't. */
  showDelivery: boolean;
  emptyTitle: string;
  emptyMessage: string;
  loadErrorMessage: string;
}

type StatusFilter = 'all' | 'completed' | 'pending' | 'cancelled';

const STATUS_FILTERS: { id: StatusFilter; label: string }[] = [
  { id: 'completed', label: 'Completed (paid)' },
  { id: 'pending', label: 'Pending payment' },
  { id: 'cancelled', label: 'Cancelled / refunded' },
  { id: 'all', label: 'All orders' },
];

function matchesStatus(o: AdminOrderListItem, f: StatusFilter): boolean {
  const paid = o.paymentStatus === 'Captured' || o.paymentStatus === 'Refunded';
  switch (f) {
    case 'completed': return paid && o.status !== 'Cancelled' && !o.cancelledRefunded;
    case 'pending': return o.status === 'PendingPayment';
    case 'cancelled': return o.status === 'Cancelled' || !!o.cancelledRefunded;
    default: return true;
  }
}

function statusText(o: AdminOrderListItem): string {
  if (o.cancelledRefunded) return 'Cancelled & refunded';
  return o.status === 'Shipped' ? 'Dispatched' : o.status === 'InProduction' ? 'In production' : o.status;
}

/** Picking a date on an empty datetime field makes the browser use the current time; use 5 PM instead. */
function withDefaultTime(previous: string, next: string): string {
  return !previous && next ? `${next.slice(0, 10)}T17:00` : next;
}

const STATUS_NAMES: Partial<Record<OrderStatus, string>> = {
  Confirmed: 'Confirmed',
  InProduction: 'In production',
  Shipped: 'Dispatched',
  Delivered: 'Delivered',
};

/** Forward steps offered in the row menu for a physical order. */
const NEXT_STATUSES: Partial<Record<OrderStatus, OrderStatus[]>> = {
  Confirmed: ['InProduction', 'Shipped'],
  InProduction: ['Shipped', 'Delivered'],
  Shipped: ['Delivered'],
};

/** One step back, to undo a status set by mistake. */
const PREVIOUS_STATUS: Partial<Record<OrderStatus, OrderStatus>> = {
  InProduction: 'Confirmed',
  Shipped: 'InProduction',
  Delivered: 'Shipped',
};

/** Local `datetime-local` value for 5 PM, `dayOffset` days from today. */
function localFivePm(dayOffset: number): string {
  const d = new Date();
  d.setDate(d.getDate() + dayOffset);
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T17:00`;
}

function displayOrDash(value: string | null | undefined): string {
  const trimmed = (value ?? '').trim();
  return trimmed.length > 0 ? trimmed : '—';
}

/** Big orders list dozens of codes; show the first few and the count, the full list is in the tooltip. */
function summarizeCodes(codes: string | null | undefined, keep = 2): string {
  const list = (codes ?? '').split(',').map((c) => c.trim()).filter(Boolean);
  if (list.length === 0) return '—';
  if (list.length <= keep) return list.join(', ');
  return `${list.slice(0, keep).join(', ')} +${list.length - keep} more`;
}

const ROOM_LABEL: Record<string, string> = {
  Handmade: 'Handmade',
  Essentials: 'Crochet Essentials',
  Combined: 'Combined',
};

type ColumnDef = {
  id: string;
  label: string;
  width: number;
  /** Shown only on the product-orders page (shop items). */
  shopOnly?: boolean;
  /** Cannot be hidden. */
  locked?: boolean;
  clip?: boolean;
  render: (order: AdminOrderListItem) => ReactNode;
  title?: (order: AdminOrderListItem) => string | undefined;
};

const COLUMNS: ColumnDef[] = [
  {
    id: 'order', label: 'Order', width: 190, locked: true, clip: true,
    render: (o) => <span style={{ fontWeight: 600 }}>{o.orderNumber}</span>,
    title: (o) => o.orderNumber,
  },
  { id: 'customer', label: 'Customer', width: 130, clip: true, render: (o) => (<><PlatformIcons phone={o.customerPhone} email={o.customerEmail} />{displayOrDash(o.customerName)}</>), title: (o) => displayOrDash(o.customerName) },
  { id: 'email', label: 'Email', width: 230, clip: true, render: (o) => displayOrDash(o.customerEmail), title: (o) => displayOrDash(o.customerEmail) },
  { id: 'phone', label: 'Phone', width: 130, clip: true, render: (o) => displayOrDash(o.customerPhone), title: (o) => displayOrDash(o.customerPhone) },
  { id: 'title', label: 'Title', width: 190, clip: true, render: (o) => displayOrDash(o.titleSummary), title: (o) => displayOrDash(o.titleSummary) },
  { id: 'productId', label: 'Product ID', width: 140, shopOnly: true, clip: true, render: (o) => summarizeCodes(o.productCodes), title: (o) => displayOrDash(o.productCodes) },
  { id: 'quantity', label: 'Qty', width: 60, shopOnly: true, render: (o) => (o.hasPhysicalItems && o.productQuantity !== undefined ? o.productQuantity : '—') },
  {
    id: 'category', label: 'Category', width: 170, shopOnly: true, clip: true,
    render: (o) => (o.productRoom ? ROOM_LABEL[o.productRoom] ?? o.productRoom : '—'),
  },
  { id: 'amount', label: 'Amount', width: 104, render: (o) => formatMoney(o.totalAmount, o.currency) },
  { id: 'shipping', label: 'Delivery charge', width: 130, shopOnly: true, render: (o) => (o.hasPhysicalItems ? formatMoney(o.shippingAmount ?? 0, o.currency) : '—') },
  { id: 'payment', label: 'Payment', width: 110, render: (o) => o.paymentStatus ?? '—' },
  {
    id: 'status', label: 'Status', width: 160,
    render: (o) => (
      <span className={`badge badge--${o.cancelledRefunded ? 'cancelled' : o.status.toLowerCase()}`}>
        {statusText(o)}
      </span>
    ),
  },
  {
    id: 'delivery', label: 'Delivery', width: 210, clip: true,
    render: (o) =>
      o.hasPhysicalItems
        ? o.deliveryDateOverridden
          ? `Overridden · ${o.deliveryLabel ?? ''}`
          : (o.deliveryLabel ?? '—')
        : 'Digital',
  },
];

const ACTIONS_WIDTH = 60;
const ALWAYS_EXPORT = ['phone', 'title', 'quantity', 'shipping'];

/** Plain values written to Excel for each column id (numbers stay numeric). */
const EXCEL_VALUE: Record<string, (o: AdminOrderListItem) => string | number | null> = {
  order: (o) => o.orderNumber,
  customer: (o) => o.customerName,
  email: (o) => o.customerEmail ?? null,
  phone: (o) => o.customerPhone,
  title: (o) => o.itemsDetail || o.titleSummary || null,
  productId: (o) => o.productCodes ?? null,
  quantity: (o) => (o.hasPhysicalItems ? (o.productQuantity ?? null) : null),
  category: (o) => (o.productRoom ? ROOM_LABEL[o.productRoom] ?? o.productRoom : null),
  amount: (o) => o.totalAmount,
  shipping: (o) => (o.hasPhysicalItems ? (o.shippingAmount ?? 0) : null),
  payment: (o) => o.paymentStatus ?? null,
  status: statusText,
  delivery: (o) =>
    o.hasPhysicalItems
      ? o.deliveryDateOverridden
        ? `Overridden · ${o.deliveryLabel ?? ''}`
        : (o.deliveryLabel ?? null)
      : 'Digital',
};

function readHidden(key: string): string[] {
  try {
    const raw = window.localStorage.getItem(key);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed) ? parsed.filter((v): v is string => typeof v === 'string') : [];
  } catch {
    return [];
  }
}

/**
 * Shared table for the two order-tracking pages (product orders, course &
 * video orders). Both pull from the same admin order list and split it
 * client-side — there's no separate API per order type, so this keeps the
 * two pages' fetch/render logic in sync.
 */
export function OrderList({
  title,
  subtitle,
  filter,
  showDelivery,
  emptyTitle,
  emptyMessage,
  loadErrorMessage,
}: OrderListProps) {
  const [orders, setOrders] = useState<AdminOrderListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [deletingId, setDeletingId] = useState<string | null>(null);
  const [statusUpdatingId, setStatusUpdatingId] = useState<string | null>(null);

  const storageKey = `vivi.admin.orderColumns.${showDelivery ? 'shop' : 'digital'}`;
  const [hidden, setHidden] = useState<string[]>(() => readHidden(storageKey));
  const [pickerOpen, setPickerOpen] = useState(false);
  const [exporting, setExporting] = useState(false);
  // Default window: orders received 12 Oct 5:00 PM to 13 Oct 5:00 PM (local time); Clear shows every date.
  // Default window: yesterday 5 PM to today 5 PM.
  const [fromValue, setFromValue] = useState(() => localFivePm(-1));
  const [toValue, setToValue] = useState(() => localFivePm(0));
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('completed');
  const pickerRef = useRef<HTMLDivElement>(null);

  // Columns this page can offer (delivery + shop columns only apply to physical orders).
  const available = useMemo(
    () => COLUMNS.filter((c) => (showDelivery ? true : !c.shopOnly && c.id !== 'delivery')).map((c) => {
      if (showDelivery || c.id !== 'title') return c;
      const courseTitle = (o: AdminOrderListItem) => displayOrDash(o.courseTitleSummary || o.titleSummary);
      return { ...c, render: courseTitle, title: courseTitle };
    }),
    [showDelivery],
  );
  const columns = available.filter((c) => c.locked || !hidden.includes(c.id));
  const tableWidth = columns.reduce((sum, c) => sum + c.width, ACTIONS_WIDTH);

  useEffect(() => {
    try {
      window.localStorage.setItem(storageKey, JSON.stringify(hidden));
    } catch {
      // Preference is a convenience only.
    }
  }, [hidden, storageKey]);

  useEffect(() => {
    if (!pickerOpen) return;
    function onDown(e: MouseEvent) {
      if (pickerRef.current && !pickerRef.current.contains(e.target as Node)) setPickerOpen(false);
    }
    function onKey(e: KeyboardEvent) {
      if (e.key === 'Escape') setPickerOpen(false);
    }
    document.addEventListener('mousedown', onDown);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDown);
      document.removeEventListener('keydown', onKey);
    };
  }, [pickerOpen]);

  function toggleColumn(id: string) {
    setHidden((prev) => (prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]));
  }

  useEffect(() => {
    let cancelled = false;
    async function load() {
      setLoading(true);
      setError(null);
      try {
        const data = await listAdminOrders();
        if (!cancelled) setOrders(data);
      } catch (err) {
        if (!cancelled) {
          setError(err instanceof ApiClientError ? err.message : loadErrorMessage);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    }
    void load();
    return () => {
      cancelled = true;
    };
  }, [loadErrorMessage]);

  async function handleDelete(order: AdminOrderListItem) {
    const ok = await confirmDialog(
      `Delete order ${order.orderNumber}?\n\nThis permanently removes the order, payments, and any linked course access or live bookings. Product stock is restored when it was deducted. This cannot be undone.`,
    );
    if (!ok) return;

    setDeletingId(order.id);
    setError(null);
    try {
      await deleteAdminOrder(order.id);
      setOrders((prev) => prev.filter((o) => o.id !== order.id));
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : 'Failed to delete order.');
    } finally {
      setDeletingId(null);
    }
  }

  async function handleStatusChange(order: AdminOrderListItem, status: OrderStatus, revert = false) {
    if (revert) {
      const ok = await confirmDialog(
        `Revert order ${order.orderNumber} from "${STATUS_NAMES[order.status]}" back to "${STATUS_NAMES[status]}"?\n\nThe customer will see the earlier status again.`,
      );
      if (!ok) return;
    }

    setStatusUpdatingId(order.id);
    setError(null);
    try {
      const updated = await updateOrderStatus(order.id, { status });
      setOrders((prev) => prev.map((o) => (o.id === order.id ? { ...o, status: updated.status } : o)));
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : 'Could not update order status.');
    } finally {
      setStatusUpdatingId(null);
    }
  }

  async function handleMark(order: AdminOrderListItem) {
    const marked = !order.cancelledRefunded;
    if (!(await confirmDialog(cancelledRefundedPrompt(order.orderNumber, marked)))) return;

    setStatusUpdatingId(order.id);
    setError(null);
    try {
      const updated = await setCancelledRefunded(order.id, marked);
      setOrders((prev) => prev.map((o) => (o.id === order.id ? { ...o, cancelledRefunded: updated.cancelledRefunded } : o)));
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : 'Could not update the order.');
    } finally {
      setStatusUpdatingId(null);
    }
  }

  function markMenuItems(order: AdminOrderListItem) {
    const paid = order.paymentStatus === 'Captured' || order.paymentStatus === 'Refunded';
    if (!order.hasPhysicalItems || !paid || order.status === 'Cancelled') return [];
    return [{
      id: 'cancelled-refunded',
      label: order.cancelledRefunded ? 'Remove cancelled mark' : 'Mark cancelled & refunded',
      disabled: statusUpdatingId === order.id,
      onClick: () => void handleMark(order),
    }];
  }

  function statusMenuItems(order: AdminOrderListItem) {
    if (!order.hasPhysicalItems) return [];
    const busy = statusUpdatingId === order.id;
    const forward = (NEXT_STATUSES[order.status] ?? []).map((status) => ({
      id: `status-${status}`,
      label: status === 'InProduction' ? 'Mark in production' : status === 'Shipped' ? 'Mark dispatched' : 'Mark delivered',
      disabled: busy,
      onClick: () => void handleStatusChange(order, status),
    }));
    const previous = PREVIOUS_STATUS[order.status];
    const revert = previous
      ? [{
          id: 'status-revert',
          label: `Revert to ${STATUS_NAMES[previous]?.toLowerCase()}`,
          disabled: busy,
          onClick: () => void handleStatusChange(order, previous, true),
        }]
      : [];
    return [...forward, ...revert];
  }

  const pageOrders = orders.filter(filter);

  // Received window, local time. Empty bounds are open-ended.
  const windowRange = useMemo(() => {
    const from = fromValue ? new Date(fromValue) : null;
    const to = toValue ? new Date(toValue) : null;
    return from || to ? { from, to } : null;
  }, [fromValue, toValue]);
  const visibleOrders = pageOrders.filter((o) => {
    if (!matchesStatus(o, statusFilter)) return false;
    const t = parseApiDate(o.createdAt);
    return !(windowRange?.from && t < windowRange.from) && !(windowRange?.to && t >= windowRange.to);
  });

  async function handleExport() {
    setExporting(true);
    try {
      const sheetColumns: ExcelColumn<AdminOrderListItem>[] = [
        // Phone, title and quantity are always exported, even when hidden in the table.
        ...available.filter((c) => c.locked || !hidden.includes(c.id) || ALWAYS_EXPORT.includes(c.id)).map((c) => ({
          header: c.label,
          width: Math.max(10, Math.round(c.width / 7)),
          value: EXCEL_VALUE[c.id],
        })),
        ...(showDelivery
          ? [{ header: 'Address', width: 48, value: (o: AdminOrderListItem) => o.shippingAddress || null }]
          : []),
        { header: 'Placed on', width: 20, value: (o: AdminOrderListItem) => parseApiDate(o.createdAt) },
      ];
      await downloadExcel(showDelivery ? 'product-orders' : 'course-orders', 'Orders', sheetColumns, visibleOrders);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not create the Excel file.');
    } finally {
      setExporting(false);
    }
  }

  return (
    <>
      <header className="page-header">
        <div>
          <h1 className="page-header__title">{title}</h1>
          <p className="page-header__subtitle">{subtitle}</p>
        </div>
      </header>

      {!loading && pageOrders.length > 0 && (
        <div className="page-toolbar">
          <div className="column-picker" ref={pickerRef}>
            <button
              type="button"
              className="btn btn--secondary btn--sm"
              aria-haspopup="true"
              aria-expanded={pickerOpen}
              onClick={() => setPickerOpen((v) => !v)}
            >
              Columns ({columns.length}/{available.length})
            </button>
            {pickerOpen && (
              <div className="column-picker__panel" role="group" aria-label="Choose columns">
                {available.map((c) => (
                  <label key={c.id} className={`column-picker__item${c.locked ? ' column-picker__item--locked' : ''}`}>
                    <input
                      type="checkbox"
                      checked={c.locked || !hidden.includes(c.id)}
                      disabled={c.locked}
                      onChange={() => toggleColumn(c.id)}
                    />
                    <span>{c.label}</span>
                  </label>
                ))}
                {hidden.length > 0 && (
                  <button type="button" className="btn btn--ghost btn--sm column-picker__reset" onClick={() => setHidden([])}>
                    Show all
                  </button>
                )}
              </div>
            )}
          </div>
          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
            <span>Status</span>
            <select
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value as StatusFilter)}
              style={{ padding: '6px 8px' }}
            >
              {STATUS_FILTERS.map((f) => (
                <option key={f.id} value={f.id}>{f.label}</option>
              ))}
            </select>
          </label>
          {showDelivery && (<>
          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
            <span>Received from</span>
            <input
              type="datetime-local"
              value={fromValue}
              onChange={(e) => setFromValue(withDefaultTime(fromValue, e.target.value))}
              style={{ padding: '6px 8px' }}
            />
          </label>
          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
            <span>to</span>
            <input
              type="datetime-local"
              value={toValue}
              onChange={(e) => setToValue(withDefaultTime(toValue, e.target.value))}
              style={{ padding: '6px 8px' }}
            />
          </label>
          {fromValue || toValue ? (
            <button
              type="button"
              className="btn btn--ghost btn--sm"
              onClick={() => { setFromValue(''); setToValue(''); }}
            >
              Clear dates
            </button>
          ) : null}
          </>)}
          <button
            type="button"
            className="btn btn--secondary btn--sm"
            disabled={exporting}
            onClick={() => void handleExport()}
          >
            {exporting ? 'Preparing…' : 'Download Excel'}
          </button>
        </div>
      )}

      {loading && (
        <div className="loading-state">
          <p>Loading orders…</p>
        </div>
      )}

      {error && (
        <div className="error-state">
          <h3>Could not load orders</h3>
          <p>{error}</p>
        </div>
      )}

      {!loading && !error && visibleOrders.length === 0 && (
        <div className="empty-state">
          <h3>{pageOrders.length > 0 ? 'No orders match these filters' : emptyTitle}</h3>
          <p>{pageOrders.length > 0 ? 'Try another status or widen the date range.' : emptyMessage}</p>
        </div>
      )}

      {!loading && visibleOrders.length > 0 && (
        <div className="table-wrap">
          <table className="data-table data-table--orders" style={{ minWidth: tableWidth }}>
            <colgroup>
              {columns.map((c) => (
                <col key={c.id} style={{ width: c.width }} />
              ))}
              <col style={{ width: ACTIONS_WIDTH }} />
            </colgroup>
            <thead>
              <tr>
                {columns.map((c) => (
                  <th key={c.id}>{c.label}</th>
                ))}
                <th className="col-actions" aria-label="Actions" />
              </tr>
            </thead>
            <tbody>
              {visibleOrders.map((order) => (
                <tr key={order.id}>
                  {columns.map((c) => {
                    const tip = c.title?.(order);
                    return (
                      <td
                        key={c.id}
                        className={c.clip ? 'col-clip' : c.id === 'amount' || c.id === 'payment' ? 'col-nowrap' : undefined}
                        title={tip === '—' ? undefined : tip}
                      >
                        {c.clip ? <span className="cell-clamp">{c.render(order)}</span> : c.render(order)}
                      </td>
                    );
                  })}
                  <td className="col-actions">
                    <div className="data-table__actions">
                      <RowActionsMenu
                        label={`Actions for order ${order.orderNumber}`}
                        disabled={deletingId === order.id || statusUpdatingId === order.id}
                        items={[
                          { id: 'view', label: 'View order', to: `/orders/${order.id}` },
                          ...statusMenuItems(order),
                          ...markMenuItems(order),
                          {
                            id: 'delete',
                            label: deletingId === order.id ? 'Deleting…' : 'Delete order',
                            danger: true,
                            disabled: deletingId === order.id,
                            onClick: () => void handleDelete(order),
                          },
                        ]}
                      />
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
}
