import { useEffect, useState } from "react";
import { clock, shot } from "./shot";

/** الوقت الحالي، يتحدث كل `ms` (ثابت في وضع التصوير). */
export function useNow(ms = 1000): Date {
  const [now, setNow] = useState(clock);
  useEffect(() => {
    if (shot.now) return;
    const id = setInterval(() => setNow(new Date()), ms);
    return () => clearInterval(id);
  }, [ms]);
  return now;
}
