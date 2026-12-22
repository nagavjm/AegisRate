import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter } from 'k6/metrics';

const allowedRequests = new Counter('aegisrate_allowed_requests');
const rateLimitedRequests = new Counter('aegisrate_rate_limited_requests');

export const options = {
  stages: [
    { duration: '10s', target: 10 },
    { duration: '20s', target: 25 },
    { duration: '10s', target: 0 },
  ],
  thresholds: {
    http_req_duration: ['p(95)<500'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5034';

export default function () {
  const res = http.get(`${BASE_URL}/api/resources/res-1`, {
    headers: {
      'X-Api-Key': 'k6-demo-client-key',
      'X-Tenant-Id': 'tenant-k6',
    },
  });

  if (res.status === 200) {
    allowedRequests.add(1);
    check(res, {
      'has RateLimit-Limit header': (r) => r.headers['Ratelimit-Limit'] !== undefined || r.headers['RateLimit-Limit'] !== undefined,
      'has X-Cache header': (r) => r.headers['X-Cache'] !== undefined,
    });
  } else if (res.status === 429) {
    rateLimitedRequests.add(1);
    check(res, {
      '429 includes Retry-After header': (r) => r.headers['Retry-After'] !== undefined,
    });
  } else {
    check(res, {
      'unexpected status': () => false,
    });
  }

  sleep(0.05);
}
