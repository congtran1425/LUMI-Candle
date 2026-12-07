const featuredProducts = document.getElementById('lumi-products-carousel');
const carouselStatus = document.getElementById('lumi-carousel-status');

bootstrap.Carousel.getOrCreateInstance(featuredProducts, { pause: false });

featuredProducts.addEventListener('slid.bs.carousel', event => {
    carouselStatus.textContent = event.relatedTarget.querySelector('h3').textContent;
});
