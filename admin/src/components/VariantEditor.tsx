import { useEffect, useState, type FormEvent } from 'react';
import { createProduct, getProduct, publishProduct, unpublishProduct, updateProduct, uploadProductImage } from '../api/products';
import { ApiClientError } from '../api/client';
import type { Product, ProductRequest } from '../types';
import { validateImageFile } from '../utils/format';
import { convertHeicToJpeg, isHeicImage } from '../utils/productImagePrepare';
import { toProductRequest } from '../utils/productRequest';
import { ProductImageCropModal } from './ProductImageCropModal';

export interface OptionDefaults {
  price?: number | '';
  mrp?: number | null;
  stock?: number | '';
}

interface Props {
  parentId: string;
  optionLabel: string;
  /** The option being edited; null adds a new one. */
  variant: Product | null;
  /** Main description, so a copy of it isn't treated as the option's own. */
  parentDescription: string;
  defaults: OptionDefaults;
  sortOrder: number;
  onSaved: (addAnother: boolean) => Promise<void>;
  onCancel: () => void;
}

/** Adds or edits one option (details, description and photo) without leaving the product page. */
export function VariantEditor(props: Props) {
  const { parentId, optionLabel, variant, parentDescription, defaults, sortOrder, onSaved, onCancel } = props;
  const own = variant?.description?.trim() ?? '';
  const [name, setName] = useState(variant?.colourName ?? '');
  const [price, setPrice] = useState(String(variant?.price ?? defaults.price ?? ''));
  const [mrp, setMrp] = useState(String(variant?.mrp ?? defaults.mrp ?? ''));
  const [stock, setStock] = useState(String(variant?.availableStock ?? defaults.stock ?? ''));
  const [code, setCode] = useState(variant?.productCode ?? '');
  const [colourHex, setColourHex] = useState(variant?.colourHex ?? '');
  const [description, setDescription] = useState(own === parentDescription.trim() ? '' : own);
  const [visible, setVisible] = useState(variant ? variant.status === 'Published' : true);
  const [photo, setPhoto] = useState<File | null>(null);
  const [cropFile, setCropFile] = useState<File | null>(null);
  // Kept once created, so retrying after a failed photo upload doesn't add the option twice.
  const [savedId, setSavedId] = useState(variant?.id ?? null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [preview, setPreview] = useState<string | null>(null);
  useEffect(() => {
    if (!photo) return setPreview(null);
    const url = URL.createObjectURL(photo);
    setPreview(url);
    return () => URL.revokeObjectURL(url);
  }, [photo]);
  const shown = preview ?? variant?.imageUrl;

  async function pickPhoto(original: File | undefined) {
    if (!original) return;
    setError(null);
    try {
      const file = isHeicImage(original) ? await convertHeicToJpeg(original) : original;
      const check = validateImageFile(file, 25 * 1024 * 1024);
      if (!check.valid) throw new Error(check.error ?? 'Invalid image');
      setCropFile(file);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not read this photo.');
    }
  }

  async function save(e: FormEvent) {
    e.preventDefault();
    const addAnother = (e.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'another';
    setSaving(true);
    setError(null);
    try {
      const base = toProductRequest(await getProduct(savedId ?? parentId));
      const payload: ProductRequest = {
        ...base,
        ...(savedId ? {} : {
          parentProductId: parentId,
          variantOptionName: null,
          spec1: null,
          spec2: null,
          ballWeight: null,
          yarnLength: null,
          crochetHookSize: null,
          fibreBlend: null,
          yarnWeight: null,
          needleSize: null,
          sortOrder,
        }),
        colourName: name.trim(),
        colourHex: colourHex || null,
        productCode: code.trim() || null,
        price: Number(price),
        mrp: Number(mrp) || null,
        availableStock: Math.floor(Number(stock)),
        description: description.trim() || null,
      };
      let id = savedId;
      if (id) {
        await updateProduct(id, payload);
      } else {
        id = (await createProduct(payload)).id;
        setSavedId(id);
      }
      if (photo) {
        await uploadProductImage(id, photo, true);
        setPhoto(null);
      }
      await (visible ? publishProduct(id) : unpublishProduct(id));
      await onSaved(addAnother);
    } catch (err) {
      setError(err instanceof ApiClientError || err instanceof Error ? err.message : 'Could not save this option.');
    } finally {
      setSaving(false);
    }
  }

  const showSwatch = /colou?r/i.test(optionLabel) || Boolean(colourHex);

  return (
    <>
      <form className="form-dense" onSubmit={save} aria-label={variant ? 'Edit option' : 'Add option'}>
        <h3 className="form-section__title">{variant ? `Edit ${variant.colourName ?? 'option'}` : 'New option'}</h3>
        {error && <div className="form-error" role="alert">{error}</div>}
        <div className="form-grid-6">
          <div className="form-field span-2">
            <label htmlFor="optionName">{optionLabel} name</label>
            <input id="optionName" required autoFocus maxLength={40} placeholder="e.g. Beginner Kit" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="form-field">
            <label htmlFor="optionPrice">Price (₹)</label>
            <input id="optionPrice" type="number" required min={0} value={price} onChange={(e) => setPrice(e.target.value)} />
          </div>
          <div className="form-field">
            <label htmlFor="optionMrp">MRP (₹, optional)</label>
            <input id="optionMrp" type="number" min={0} placeholder="Strike-through" value={mrp} onChange={(e) => setMrp(e.target.value)} />
          </div>
          <div className="form-field">
            <label htmlFor="optionStock">Stock</label>
            <input id="optionStock" type="number" required min={0} step={1} value={stock} onChange={(e) => setStock(e.target.value)} />
          </div>
          <div className="form-field">
            <label htmlFor="optionCode">Product code (optional)</label>
            <input id="optionCode" maxLength={40} value={code} onChange={(e) => setCode(e.target.value)} />
          </div>
          {showSwatch ? (
            <div className="form-field">
              <label htmlFor="optionColour">Swatch colour</label>
              <input id="optionColour" type="color" value={/^#[0-9a-f]{6}$/i.test(colourHex) ? colourHex : '#cccccc'} onChange={(e) => setColourHex(e.target.value.toUpperCase())} />
            </div>
          ) : null}
          <div className="form-field span-6">
            <div className="form-label-row">
              <label htmlFor="optionDescription">What customers get</label>
              <span className="form-hint">{description.length}/2000</span>
            </div>
            <textarea id="optionDescription" rows={6} maxLength={2000} placeholder="One item per line, e.g. Crochet hook (4 mm) – 1 pc. Leave empty to show the main description." value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
          <div className="form-field span-6">
            <label htmlFor="optionPhoto">{variant?.imageUrl ? 'Replace photo' : 'Photo'}</label>
            {shown ? <img src={shown} alt={`Photo of ${name || 'this option'}`} width={120} height={120} style={{ objectFit: 'contain', display: 'block', marginBottom: 8 }} /> : null}
            <input id="optionPhoto" type="file" accept=".jpg,.jpeg,.png,.webp,.heic,.heif,image/*" onChange={(e) => { void pickPhoto(e.target.files?.[0]); e.target.value = ''; }} />
            {photo ? <span className="form-hint">Photo ready. It uploads when you save.</span> : null}
          </div>
          <label className="choice span-6">
            <input type="checkbox" checked={visible} onChange={(e) => setVisible(e.target.checked)} />
            <span>Show in app</span>
          </label>
        </div>
        <div className="form-actions">
          <button type="submit" className="btn btn--primary" disabled={saving}>{saving ? 'Saving…' : 'Save option'}</button>
          {!variant ? (
            <button type="submit" value="another" className="btn btn--ghost" disabled={saving}>Save and add another</button>
          ) : null}
          <button type="button" className="btn btn--ghost" disabled={saving} onClick={onCancel}>Cancel</button>
        </div>
      </form>
      {cropFile ? (
        <ProductImageCropModal
          file={cropFile}
          onConfirm={(prepared) => { setPhoto(prepared); setCropFile(null); }}
          onCancel={() => setCropFile(null)}
        />
      ) : null}
    </>
  );
}
