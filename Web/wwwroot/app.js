async function searchFiles() {
    const query = document.getElementById('search').value;
    const response = await fetch(`/api/search?filename=${query}`);
    const results = await response.json();
    document.getElementById('results').innerHTML = JSON.stringify(results);
}