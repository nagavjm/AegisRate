import http from 'k6/http';
import { check, sleep } from 'k6';

export const options = {
  vus: 5,
  duration: '15s',
  thresholds: {
    http_req_failed: ['rate<0.1'],
    http_req_duration: ['p(95)<1000'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5034';
const SCENARIOS = [
  'cache-aside',
  'write-through',
  'cache-stampede',
  'cache-penetration',
  'cache-avalanche',
];

export default function () {
  const scenario = SCENARIOS[__ITER % SCENARIOS.length];
  const payload = JSON.stringify({
    resourceId: 'res-1',
    requestCount: 5,
    enableStampedeProtection: true,
    enableNegativeCaching: true,
  });

  const res = http.post(`${BASE_URL}/api/demo/scenarios/${scenario}`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'status is 200 or 429': (r) => r.status === 200 || r.status === 429,
  });

  sleep(0.2);
}
