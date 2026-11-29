const gateway = process.env.SORTE_GATEWAY_URL || 'http://localhost:11000';

module.exports = {
  '/builder': {
    target: gateway,
    changeOrigin: true,
    bypass: request => {
      // Keep browser navigation on Angular's dev server; proxy API calls.
      if (request.method === 'GET' && request.headers.accept?.includes('text/html')) {
        return request.url;
      }
      return undefined;
    }
  },
  '/blob': {
    target: gateway,
    changeOrigin: true
  },
  '/auth': {
    target: gateway,
    changeOrigin: true
  }
};
