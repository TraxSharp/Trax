import { useEffect, useState } from "react";
import { myOrders, type MyOrdersNode } from "./trax/index.g";

type Order = NonNullable<MyOrdersNode>;

// The orders the signed-in person may read: a customer's own, or every order for staff.
export function MyOrders({ title = "Your orders" }: { title?: string }) {
  const [orders, setOrders] = useState<Order[]>([]);

  useEffect(() => {
    myOrders().then((page) => setOrders(page?.nodes?.filter((o) => o !== null) ?? []));
  }, []);

  return (
    <section>
      <h2>{title}</h2>
      <ul>
        {orders.map((o) => (
          <li key={o.id}>
            {new Date(o.placedAt).toLocaleString()}: {o.total}
          </li>
        ))}
      </ul>
    </section>
  );
}
