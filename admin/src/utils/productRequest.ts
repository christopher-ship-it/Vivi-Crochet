import type { Product, ProductRequest } from '../types';

/** An existing product as a save request, so one field can be changed without losing the others. */
export function toProductRequest(p: Product): ProductRequest {
  return {
    name: p.name,
    productCode: p.productCode ?? null,
    category: p.category,
    description: p.description ?? null,
    price: p.price,
    mrp: p.mrp ?? null,
    spec1: p.spec1 ?? null,
    spec2: p.spec2 ?? null,
    ballWeight: p.ballWeight ?? null,
    yarnLength: p.yarnLength ?? null,
    crochetHookSize: p.crochetHookSize ?? null,
    fibreBlend: p.fibreBlend ?? null,
    yarnWeight: p.yarnWeight ?? null,
    needleSize: p.needleSize ?? null,
    colourName: p.colourName ?? null,
    colourHex: p.colourHex ?? null,
    parentProductId: p.parentProductId ?? null,
    variantOptionName: p.variantOptionName ?? null,
    courseId: p.courseId ?? null,
    sortOrder: p.sortOrder,
    productType: p.productType ?? 'Resell',
    availableStock: p.availableStock ?? 0,
    recommendedEssentialIds: (p.recommendedEssentials ?? []).map((e) => e.id),
  };
}
