import { apiRequest } from './client';
import type { AdminCustomerListItem } from '../types';

export async function listAdminCustomers(q?: string): Promise<AdminCustomerListItem[]> {
  const params = new URLSearchParams();
  if (q?.trim()) params.set('q', q.trim());
  const query = params.toString();
  return apiRequest<AdminCustomerListItem[]>(
    `/api/admin/customers${query ? `?${query}` : ''}`,
  );
}

export async function deleteAdminCustomer(id: string): Promise<void> {
  await apiRequest<void>(`/api/admin/customers/${id}`, { method: 'DELETE' });
}

export interface CustomerPlatformsEntry {
  phone: string;
  email: string;
  platforms: string[];
}

export async function getCustomerPlatforms(): Promise<CustomerPlatformsEntry[]> {
  return apiRequest<CustomerPlatformsEntry[]>('/api/admin/customers/platforms');
}
