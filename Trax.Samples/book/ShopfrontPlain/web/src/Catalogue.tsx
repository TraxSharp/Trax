import { useEffect, useState } from "react";
import { ApiError } from "./api/http";
import { catalogue, placeOrder } from "./api/shop";
import type { Product } from "./api/types";

export function Catalogue({
  onPlaced,
  onAdd,
}: {
  onPlaced: (runId: string) => void;
  // Puts the product in the cart, when the cart can take it.
  onAdd?: (sku: string) => void;
}) {
  const [products, setProducts] = useState<Product[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    catalogue().then(setProducts);
  }, []);

  async function buy(sku: string) {
    setError(null);
    try {
      const placed = await placeOrder({ lines: [{ sku, quantity: 1 }], paymentToken: "tok_visa" });
      onPlaced(placed.runId);
    } catch (e) {
      // A refusal the hub meant the customer to read, such as "CAP is out of stock."
      setError(e instanceof ApiError ? e.message : "Something went wrong.");
    }
  }

  return (
    <section>
      <h2>Catalogue</h2>
      <ul>
        {products.map((p) => (
          <li key={p.sku}>
            {p.name}, {p.price} ({p.stock} left){" "}
            <button onClick={() => buy(p.sku)}>Buy one now</button>{" "}
            <button disabled={!onAdd} onClick={() => onAdd?.(p.sku)}>
              Add to cart
            </button>
          </li>
        ))}
      </ul>
      {error && <p role="alert">{error}</p>}
    </section>
  );
}
