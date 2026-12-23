import { apiRequest } from './client';
import type {
  AdminOrderDetail,
  AdminOrderListItem,
  UpdateDeliveryDateRequest,
} from '../types';

export async function listAdminOrders(): Promise<AdminOrderListItem[]> {
  return apiRequest<AdminOrderListItem[]>('/api/admin/orders');
}

export async function getAdminOrder(id: string): Promise<AdminOrderDetail> {
  return apiRequest<AdminOrderDetail>(`/api/admin/orders/${id}`);
}

export async function updateOrderDeliveryDate(
  id: string,
  data: UpdateDeliveryDateRequest,
): Promise<AdminOrderDetail> {
  return apiRequest<AdminOrderDetail>(`/api/admin/orders/${id}/delivery-date`, {
    method: 'PUT',
    body: JSON.stringify(data),
  });
}

export async function updateOrderStatus(
  id: string,
  data: { status: string; note?: string | null },
): Promise<AdminOrderDetail> {
  return apiRequest<AdminOrderDetail>(`/api/admin/orders/${id}/status`, {
    method: 'PUT',
    body: JSON.stringify(data),
  });
}

export function cancelledRefundedPrompt(orderNumber: string, marked: boolean): string {
  return marked
    ? `Are you sure you want to mark order ${orderNumber} as cancelled & refunded?\n\nThis only records it here. It does not refund any money: do that in Razorpay.`
    : `Are you sure you want to remove the cancelled & refunded mark from order ${orderNumber}?`;
}

/** Admin-only note; no refund is made and the customer sees no change. */
export async function setCancelledRefunded(id: string, marked: boolean): Promise<AdminOrderDetail> {
  return apiRequest<AdminOrderDetail>(`/api/admin/orders/${id}/cancelled-refunded`, {
    method: 'PUT',
    body: JSON.stringify({ marked }),
  });
}

export async function deleteAdminOrder(id: string): Promise<void> {
  await apiRequest<void>(`/api/admin/orders/${id}`, { method: 'DELETE' });
}

/** Refunds the order in full through Razorpay, cancels it, restores stock and removes course access. */
export async function cancelAndRefundOrder(id: string): Promise<AdminOrderDetail> {
  return apiRequest<AdminOrderDetail>(`/api/admin/orders/${id}/cancel-refund`, { method: 'POST' });
}
