import { Injectable } from '@angular/core';
import { httpResource } from '@angular/common/http';

// Mirrors the DTOs in Shop.Api/Catalog/CatalogEndpoints.cs.
export interface Category {
  slug: string;
  nameBs: string;
  nameEn: string;
}

export interface ProductListItem {
  slug: string;
  nameBs: string;
  nameEn: string;
  categorySlug: string;
  fromPriceFening: number;
  imageUrl: string | null;
  inStock: boolean;
}

export interface PagedResult<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export interface Variant {
  id: number;
  sku: string;
  size: string | null;
  color: string | null;
  priceFening: number;
  available: number;
}

export interface ProductDetail {
  slug: string;
  nameBs: string;
  nameEn: string;
  descriptionBs: string;
  descriptionEn: string;
  category: Category;
  priceFening: number;
  images: string[];
  variants: Variant[];
}

/** Categories rarely change: loaded once, shared by the header and pages. */
@Injectable({ providedIn: 'root' })
export class Categories {
  readonly all = httpResource<Category[]>(() => '/api/categories', { defaultValue: [] });

  bySlug(slug: string | undefined): Category | undefined {
    return this.all.value().find(c => c.slug === slug);
  }
}
