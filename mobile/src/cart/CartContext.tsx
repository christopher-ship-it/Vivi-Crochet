import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { useSession, useShoppingSession } from '../auth/SessionContext';
import type { Course, CourseType, Product } from '../types';
import { cartItemCount, cartSubtotal, clampQuantity } from './calculations';
import {
  clampQuantityToStock,
  exceedsYarnLimit,
  isYarnCategory,
  YARN_LIMIT_MESSAGE,
} from './stock';
import {
  CART_GUEST_OWNER,
  claimGuestCart,
  loadCartFromStorage,
  saveCartToStorage,
} from './storage';
import {
  cartLineKey,
  isCourseLine,
  isProductLine,
  type CartItemType,
  type CartLineItem,
} from './types';

function productToLine(product: Product, quantity: number): CartLineItem {
  const stock = product.availableStock ?? 0;
  const qty = stock <= 0 ? 0 : clampQuantityToStock(quantity, stock);
  return {
    itemType: 'Product',
    productId: product.id,
    quantity: qty,
    name: product.name,
    price: product.price,
    imageUrl: product.imageUrl,
    category: product.category,
    availableStock: stock,
    productType: product.productType ?? 'Handmade',
    colourName: product.colourName,
    productCode: product.productCode,
    colourHex: product.colourHex,
    mrp: product.mrp,
  };
}

/** Yarn pieces in the cart on every line except the given one (the order limit spans all yarn shades). */
function otherYarnQuantity(lines: CartLineItem[], exceptKey: string): number {
  return lines
    .filter((i) => isProductLine(i) && isYarnCategory(i.category) && cartLineKey(i) !== exceptKey)
    .reduce((sum, i) => sum + i.quantity, 0);
}

function courseCartItemType(type: CourseType): CartItemType {
  return type === 'Bundle' ? 'CourseBundle' : 'Course';
}

function courseToLine(course: Course, price: number): CartLineItem {
  return {
    itemType: courseCartItemType(course.type),
    courseId: course.id,
    quantity: 1,
    name: course.name,
    price,
    imageUrl: course.thumbnailUrl,
    category: course.categoryName ?? undefined,
  };
}

interface CartContextValue {
  items: CartLineItem[];
  itemCount: number;
  subtotal: number;
  isLoading: boolean;
  storageError: string | null;
  clearStorageError: () => void;
  /** True after a product was added via "Add to cart"; drives the shop's "Added to cart" bar. */
  justAdded: boolean;
  dismissJustAdded: () => void;
  /** Latest cart lines (survives concurrent async updates). */
  peekItems: () => CartLineItem[];
  addProduct: (product: Product, quantity: number) => Promise<void>;
  /**
   * Ensure this product is in the cart at the given quantity without clearing
   * other lines (e.g. crochet essentials already added).
   */
  setCartToProduct: (product: Product, quantity: number) => Promise<void>;
  /** Add or replace a course/bundle line (quantity always 1). */
  addCourse: (course: Course, price: number) => Promise<void>;
  updateQuantity: (lineKey: string, quantity: number) => Promise<void>;
  removeItem: (lineKey: string) => Promise<void>;
  clearCart: () => Promise<void>;
  replaceItems: (items: CartLineItem[]) => Promise<void>;
}

const CartContext = createContext<CartContextValue | null>(null);

export function CartProvider({ children }: { children: ReactNode }) {
  const { isLoading: sessionLoading } = useSession();
  const { user } = useShoppingSession();
  const ownerId = user?.id ?? CART_GUEST_OWNER;

  const [items, setItems] = useState<CartLineItem[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [storageError, setStorageError] = useState<string | null>(null);
  const [justAdded, setJustAdded] = useState(false);
  const dismissJustAdded = useCallback(() => setJustAdded(false), []);
  const itemsRef = useRef<CartLineItem[]>([]);
  const ownerIdRef = useRef(ownerId);
  itemsRef.current = items;
  ownerIdRef.current = ownerId;

  // Reload when the signed-in customer changes (logout / switch account).
  useEffect(() => {
    if (sessionLoading) return;

    let cancelled = false;
    async function hydrate() {
      setIsLoading(true);
      // Clear immediately so the previous account's lines never flash.
      itemsRef.current = [];
      setItems([]);
      try {
        const stored = await claimGuestCart(ownerId, await loadCartFromStorage(ownerId));
        if (!cancelled && ownerIdRef.current === ownerId) {
          itemsRef.current = stored;
          setItems(stored);
        }
      } catch (err) {
        if (!cancelled && ownerIdRef.current === ownerId) {
          setStorageError(err instanceof Error ? err.message : 'Could not load your cart.');
          itemsRef.current = [];
          setItems([]);
        }
      } finally {
        if (!cancelled && ownerIdRef.current === ownerId) setIsLoading(false);
      }
    }
    void hydrate();
    return () => {
      cancelled = true;
    };
  }, [ownerId, sessionLoading]);

  const persist = useCallback(async (next: CartLineItem[]) => {
    const owner = ownerIdRef.current;
    itemsRef.current = next;
    setItems(next);
    try {
      await saveCartToStorage(owner, next);
      // Ignore stale writes if the user switched mid-save.
      if (ownerIdRef.current !== owner) return;
      setStorageError(null);
    } catch (err) {
      if (ownerIdRef.current !== owner) return;
      setStorageError(err instanceof Error ? err.message : 'Could not save your cart.');
      throw err;
    }
  }, []);

  const addProduct = useCallback(
    async (product: Product, quantity: number) => {
      const stock = product.availableStock ?? 0;
      if (stock <= 0) {
        throw new Error('This product is out of stock.');
      }
      const current = itemsRef.current;
      const existing = current.find(
        (i) => isProductLine(i) && i.productId === product.id,
      );
      const desired = (existing?.quantity ?? 0) + quantity;
      if (exceedsYarnLimit(otherYarnQuantity(current, `product:${product.id}`), product.category, desired)) {
        throw new Error(YARN_LIMIT_MESSAGE);
      }
      if (desired > stock) {
        throw new Error(`Only ${stock} available.`);
      }
      const qty = clampQuantityToStock(desired, stock);
      const next = existing
        ? current.map((i) =>
            isProductLine(i) && i.productId === product.id
              ? productToLine(product, qty)
              : i,
          )
        : [...current, productToLine(product, qty)];
      await persist(next);
      setJustAdded(true);
    },
    [persist],
  );

  /** Upsert product qty; never wipe other cart lines (essentials, courses, etc.). */
  const setCartToProduct = useCallback(
    async (product: Product, quantity: number) => {
      const stock = product.availableStock ?? 0;
      if (stock <= 0) {
        throw new Error('This product is out of stock.');
      }
      const current = itemsRef.current;
      if (exceedsYarnLimit(otherYarnQuantity(current, `product:${product.id}`), product.category, quantity)) {
        throw new Error(YARN_LIMIT_MESSAGE);
      }
      if (quantity > stock) {
        throw new Error(`Only ${stock} available.`);
      }
      const line = productToLine(product, quantity);
      const exists = current.some(
        (i) => isProductLine(i) && i.productId === product.id,
      );
      const next = exists
        ? current.map((i) =>
            isProductLine(i) && i.productId === product.id ? line : i,
          )
        : [...current, line];
      await persist(next);
    },
    [persist],
  );

  const addCourse = useCallback(
    async (course: Course, price: number) => {
      if (price < 0) throw new Error('Invalid course price.');
      const line = courseToLine(course, price);
      const key = cartLineKey(line);
      const current = itemsRef.current;
      const exists = current.some((i) => cartLineKey(i) === key);
      const next = exists
        ? current.map((i) => (cartLineKey(i) === key ? line : i))
        : [...current, line];
      await persist(next);
    },
    [persist],
  );

  const updateQuantity = useCallback(
    async (lineKey: string, quantity: number) => {
      const current = itemsRef.current;
      const target = current.find((i) => cartLineKey(i) === lineKey);
      if (!target) return;

      if (isCourseLine(target)) {
        if (quantity <= 0) {
          await persist(current.filter((i) => cartLineKey(i) !== lineKey));
        }
        return;
      }

      if (quantity <= 0) {
        await persist(current.filter((i) => cartLineKey(i) !== lineKey));
        return;
      }

      // Only block increases: a cart already over the limit must still be reducible.
      if (quantity > target.quantity && exceedsYarnLimit(otherYarnQuantity(current, lineKey), target.category, quantity)) {
        throw new Error(YARN_LIMIT_MESSAGE);
      }

      const next = current.map((i) => {
        if (cartLineKey(i) !== lineKey) return i;
        const stock = i.availableStock;
        if (typeof stock === 'number') {
          if (stock <= 0) {
            return { ...i, quantity: Math.min(i.quantity, 1) };
          }
          return { ...i, quantity: clampQuantityToStock(quantity, stock) };
        }
        return { ...i, quantity: clampQuantity(quantity) };
      });
      await persist(next.filter((i) => i.quantity > 0));
    },
    [persist],
  );

  const removeItem = useCallback(
    async (lineKey: string) => {
      await persist(itemsRef.current.filter((i) => cartLineKey(i) !== lineKey));
    },
    [persist],
  );

  const clearCart = useCallback(async () => {
    await persist([]);
  }, [persist]);

  const replaceItems = useCallback(
    async (nextItems: CartLineItem[]) => {
      const normalized = nextItems
        .map((i) => {
          if (isCourseLine(i)) {
            return { ...i, quantity: 1 };
          }
          const stock = i.availableStock;
          if (typeof stock === 'number') {
            if (stock <= 0) {
              return { ...i, itemType: 'Product' as const, availableStock: 0 };
            }
            const qty = clampQuantityToStock(i.quantity, stock);
            return { ...i, itemType: 'Product' as const, quantity: qty };
          }
          return {
            ...i,
            itemType: 'Product' as const,
            quantity: clampQuantity(Math.max(1, i.quantity)),
          };
        })
        .filter((i) => {
          if (isCourseLine(i)) return true;
          if (typeof i.availableStock === 'number' && i.availableStock <= 0) return true;
          return i.quantity > 0;
        });
      await persist(normalized);
    },
    [persist],
  );

  const peekItems = useCallback(() => itemsRef.current, []);

  const value = useMemo<CartContextValue>(
    () => ({
      items,
      itemCount: cartItemCount(items),
      subtotal: cartSubtotal(items),
      isLoading,
      storageError,
      clearStorageError: () => setStorageError(null),
      justAdded,
      dismissJustAdded,
      peekItems,
      addProduct,
      setCartToProduct,
      addCourse,
      updateQuantity,
      removeItem,
      clearCart,
      replaceItems,
    }),
    [
      items,
      isLoading,
      storageError,
      justAdded,
      dismissJustAdded,
      peekItems,
      addProduct,
      setCartToProduct,
      addCourse,
      updateQuantity,
      removeItem,
      clearCart,
      replaceItems,
    ],
  );

  return <CartContext.Provider value={value}>{children}</CartContext.Provider>;
}

export function useCart(): CartContextValue {
  const ctx = useContext(CartContext);
  if (!ctx) throw new Error('useCart must be used within CartProvider');
  return ctx;
}
